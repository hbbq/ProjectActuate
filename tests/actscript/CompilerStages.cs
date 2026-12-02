using ProjectActuate.ActAsm;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private static void CheckCompilerStages(ProcessorTarget target)
    {
        const string source = """
            var total: int16 = -2
            /// Nested subtractions keep several operands live.
            mAiN {
                var a = total + (11 - 4)
                total = (a - (1 - (2 - (3 - (4 - (5 - 6)))))) - (15 - (14 - (13 - 12)))
            }
            """;
        SyntaxTree tree = Frontend.Parse(source);
        Require(string.Concat(tree.Tokens.Select(t => t.Text)) == source &&
            tree.Tokens.Any(t => t.Kind == TokenKind.DocComment) && tree.Entries.Single().Keyword.Text == "mAiN",
            "Syntax tree lost source trivia or keyword spelling.");
        HirProgram hir = Frontend.Bind(tree);
        HirSymbol total = hir.Symbols.Single(s => s.IsGlobal);
        HirSymbol local = hir.Symbols.Single(s => !s.IsGlobal);
        Require(total.InitialValue == -2 && local.InitialValue is null && local.Id != total.Id &&
            hir.Assignments.Count == 2 && hir.Assignments[0].Target.Id == local.Id &&
            hir.Assignments[1].Target.Id == total.Id, "Initial data, runtime stores or symbol binding lost in HIR.");
        Require(hir.Assignments[0].Value is HirBinary { Operator: "+", Left: HirRead read } binary &&
            read.Symbol.Id == total.Id && binary.Type == HirType.Int16 &&
            source.Substring(binary.OperatorSpan.Start, binary.OperatorSpan.Length) == "+",
            "Binary expression lacks int16 type, bound operand or operator origin.");

        CompiledProgram build = Build(target, "stages.act", source);
        var defined = new HashSet<int>();
        for (int id = 0; id < build.Mir.Count; id++)
        {
            var op = build.Mir[id];
            if (op is MirBinary b)
            {
                Require(defined.Contains(b.Left) && defined.Contains(b.Right) &&
                    source.Substring(b.Span.Start, b.Span.Length) == b.Operator.ToString(),
                    "MIR uses an undefined operand or lost the operator span.");
            }
            if (op is MirStore store)
                Require(defined.Contains(store.Value), "MIR stores an undefined word.");
            if (op is MirWord word)
            {
                Require(word.Type == HirType.Int16, "MIR lost int16 width.");
                defined.Add(id);
            }
        }
        Require(build.Mir[^1] is MirHalt && build.Mir.Count(op => op is MirHalt) == 1 &&
            build.Mir.OfType<MirStore>().Select(s => s.Symbol.Id).SequenceEqual(new[] { local.Id, total.Id }),
            "MIR main must have one terminating HALT and preserve the source write order.");
        WordRegisters written = WordRegisters.None;
        foreach (var instruction in build.Lir.Instructions)
        {
            Require((instruction.Reads & ~written) == 0, "LIR reads a register before its definition.");
            written |= instruction.Writes;
            if (instruction.Opcode is LirOpcode.ADD or LirOpcode.SUB)
                Require(instruction.WrittenFlags == (AvmFlags.Zero | AvmFlags.Carry | AvmFlags.Negative | AvmFlags.Overflow),
                    "Arithmetic flags are missing from the LIR clobber set.");
        }
        Require(build.Lir.Instructions[^1].Opcode == LirOpcode.HALT &&
            build.Report.SpillStores >= 3 && build.Report.TemporaryBytes >= 6,
            "Deep right operands should exercise spilling across both working registers.");
        var (cpu, image) = Load(build, target);
        Run(cpu, "nested spill/reload");
        CheckWord(cpu, Address(build, image, target, "total"), 6, "nested spill/reload");

        int cursor = 0;
        var listing = Assembler.Assemble("inspect.asm", build.Assembly).Image!.Debug!;
        foreach (var range in build.Map.Ranges)
        {
            var entry = listing.FindAt(range.Address);
            Require(range.Address == cursor && range.Length > 0 && entry?.Line == range.AssemblyLine &&
                entry.Length == range.Length && entry.IsInstruction == (range.Kind == "instruction"),
                "A source-map range disagrees with the independent ActASM listing.");
            if (range.Kind == "instruction")
                Require(range.Source is { Length: > 0 } span && span.Start >= 0 &&
                    span.Start + span.Length <= source.Length, "Instruction lost its ActScript origin.");
            cursor += range.Length;
        }
        Require(cursor == image.RequiredSpan && build.Map.Entry == image.Entry,
            "Map coverage disagrees with the serialized image.");
        Console.WriteLine("PASS syntax/trivia, typed HIR, MIR definitions, LIR clobbers, deep spills and mapped byte spans.");
    }
}
