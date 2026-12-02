using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed class BlockChecks(ProcessorTarget processor) : ProcessorExecutionChecks(processor, true, true)
    {
        private int _rejections;

        private static string Source(string body)
        {
            string globals = "var r: int16 = 0\n";
            foreach (string guard in new[] { "g", "h" })
                if (System.Text.RegularExpressions.Regex.IsMatch(body, $@"\b{guard}\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    globals += $"var {guard}: bool = false\n";
            return globals + "main { " + body + " }";
        }

        private void Inputs(string id, string body, params (bool G, bool H, short Result, string Exit)[] inputs)
        {
            string source = Source(body);
            var build = Build(target, id + ".act", source);
            foreach (var input in inputs)
            {
                string run = $"{id}-{Convert.ToInt32(input.G)}{Convert.ToInt32(input.H)}";
                var visited = new List<int>();
                var (_, cpu) = Execute(run, source, existing: build, inject: c =>
                    Set(c, build, "g", input.G) && Set(c, build, "h", input.H), observePc: visited.Add);
                if (id is "F73-A1" or "F73-A6")
                {
                    var reads = visited.Where(pc => cpu.Decode((ushort)pc).Definition!.Name == "LDBA")
                        .Select(pc => build.Map.Ranges.Single(range => range.Address == pc).Source!.Start);
                    int h = input.G ? source.IndexOf("if h", StringComparison.Ordinal) :
                        source.LastIndexOf("if h", StringComparison.Ordinal);
                    Require(reads.SequenceEqual([source.IndexOf("if g", StringComparison.Ordinal) + 3, h + 3]) &&
                        visited.Count(pc => cpu.Decode((ushort)pc).Definition!.Name == "STWA") == 2,
                        $"{run}: expected g and the selected h read, one arm assignment and one result write.");
                }
                CheckWord(cpu, build.Map.Globals.Single(s => s.Name == "r").Address, input.Result, run);
                var halt = build.Map.Ranges.Single(range => range.Address == cpu.PC - 1);
                var span = halt.Source!;
                string spelling = input.Exit == "falloff" ? "}" : input.Exit;
                Require(halt.Kind == "instruction" && halt.Owner == input.Exit &&
                    source.Substring(span.Start, span.Length) == spelling &&
                    (input.Exit != "falloff" || span.Start == source.LastIndexOf('}')),
                    $"{run}: wrong terminating site or source attribution.");
                var report = build.Report;
                var bound = report.ForwardPathBound;
                Console.WriteLine($"{run} r={input.Result} {halt.Owner}@{halt.Address:X4} static={report.StaticInstructionCount} " +
                    $"code/payload/file={report.CodeBytes}/{report.InitialImageBytes}/{report.FileBytes} " +
                    $"bound={bound?.Instructions}/{bound?.Cycles} measured={cpu.Instructions}/{cpu.Cycles}");
            }
        }

        private static bool Set(AvmCpu cpu, CompiledProgram build, string name, bool value)
        {
            var input = build.Map.Globals.SingleOrDefault(s => s.Name == name);
            return input is null ? !value : cpu.TryWriteMemory(input.Address, (byte)(value ? 1 : 0));
        }

        private void Bad(string body, string code, string token, string? related = null)
        {
            string source = Source(body);
            var diagnostic = Reject(target, body, source, code);
            var span = diagnostic.Span;
            Require(source.Substring(span.Start, span.Length) == token &&
                (related is null || diagnostic.Related is { } first && source.Substring(first.Start, first.Length) == related),
                $"{body}: wrong diagnostic span {diagnostic}.");
            _rejections++;
            Console.WriteLine($"F73-A reject {code} at {span.Line},{span.Column} ({token})");
        }

        internal void Check(ProcessorTarget wide)
        {
            const string nested = "var x: int16; if g { if h { x = 11 } else { x = 12 } } " +
                "else if h { x = 13 } else { x = 14 }; r = x";
            Inputs("F73-A1", nested, (true,true,11,"falloff"), (true,false,12,"falloff"),
                (false,true,13,"falloff"), (false,false,14,"falloff"));
            Bad("var x: int16; if g { x = 7 }; r = x", "ACT-UNASSIGNED", "x", "x");
            Bad("var x: int16; if true { x = 7 }; r = x", "ACT-UNASSIGNED", "x", "x");
            Inputs("F73-A2", "var x: int16; if g { x = 7 } else { return }; r = x",
                (true,false,7,"falloff"), (false,false,0,"return"));

            const string siblings = "{ let t = 2; r += t }; { let T = 3; r += T }";
            Inputs("F73-A3", siblings, (false,false,5,"falloff"));
            var map = Build(target, "siblings.act", Source(siblings)).Map;
            Require(map.Locals.Count == 2 && map.Locals[0].SymbolId != map.Locals[1].SymbolId &&
                map.Locals[0].ScopeId != map.Locals[1].ScopeId && map.Locals[0].Address != map.Locals[1].Address,
                "Sibling names share a scope, symbol or address.");
            Bad(siblings + "; r = t", "ACT-NAME", "t");
            Bad("{ var R = 1 }", "ACT-SHADOW", "R", "r");
            Bad("{ var t = 1; let T = 2 }", "ACT-SHADOW", "T", "t");
            Bad("{ r = later; var later = 1 }", "ACT-NAME", "later");

            Inputs("F73-A4", "r = 3; halt if g; r = 4; return if h; r = 5",
                (true,true,3,"halt"), (true,false,3,"halt"), (false,true,4,"return"), (false,false,5,"falloff"));
            Inputs("F73-A5", "var x: int16; halt; r = x", (false,false,0,"halt"));
            Bad("var x: int16; halt; r = missing", "ACT-NAME", "missing");
            Bad("var x: int16; halt; r = true", "ACT-TYPE", "true");
            Bad("if 1 {}", "ACT-TYPE", "1");
            Bad("return 1", "ACT-SYNTAX", "1");
            Bad("halt if 2", "ACT-TYPE", "2");
            Bad("return if r", "ACT-TYPE", "r");
            Bad("halt; const q = 1 / 0", "ACT-CONST-DIVZERO", "/");
            Bad("return; let t = 4; t++", "ACT-IMMUTABLE", "t", "t");
            Bad("var x: bool; if false and x {}", "ACT-UNASSIGNED", "x", "x");
            Inputs("dead-self-read", "return; var x: int16 = x", (false,false,0,"return"));
            Bad("var x: int16 = x", "ACT-UNASSIGNED", "x", "x");
            Bad("var x = x", "ACT-UNASSIGNED", "x", "x");
            Bad("var b: bool; b++; missing = 1", "ACT-UNASSIGNED", "b", "b");
            Bad("halt; var x = x", "ACT-TYPE", "x", "x");
            Bad("r = if g { 1 }", "ACT-SYNTAX", "}");
            Inputs("all-terminal", "var x: int16; if g { halt } else { return }; r = x",
                (true,false,0,"halt"), (false,false,0,"return"));
            Inputs("F73-A6", nested.Replace("} else", "} /* first\nsecond */\nelse"),
                (true,true,11,"falloff"), (true,false,12,"falloff"), (false,true,13,"falloff"), (false,false,14,"falloff"));
            Bad("if g {} /* first\nsecond */;\nelse {}", "ACT-SYNTAX", "else");
            Bad("if g\nr = 1", "ACT-SYNTAX", "\n");
            Bad("if g r = 1", "ACT-SYNTAX", "r");
            Bad("if g {} else r = 1", "ACT-SYNTAX", "r");
            Inputs("empty-block", "IF g {}\n r = 7", (true,false,7,"falloff"), (false,false,7,"falloff"));
            Require(Build(target, "no-zero.act", Source("{ var unused: int16 }")).Lir.Instructions
                .Select(i => i.Opcode).SequenceEqual([LirOpcode.HALT]), "Uninitialized local emitted instructions.");
            Inputs("deep-block", new string('{', 127) + "r = 8" + new string('}', 127), (false,false,8,"falloff"));
            Bad(new string('{', 128) + new string('}', 128), "ACT-SYNTAX-LIMIT", "{");
            string guardFault = Source("r = 2; return if (1 / (r - 2)) == 1; r = 99");
            var (guardBuild, guardCpu) = Execute("fault-in-return-guard", guardFault, guardFault.IndexOf('/'));
            CheckWord(guardCpu, guardBuild.Map.Globals.Single(s => s.Name == "r").Address, 2, "faulting guard");
            CheckKernel(wide);
            CheckGraphRejections();
            Console.WriteLine($"PASS Slice A block checks: {_rows.Count} serialized executions, {_rejections} positioned diagnostics.");
        }

        private void CheckKernel(ProcessorTarget wide)
        {
            const string source = """
                var gate: bool = false
                var w: uint32 = 65535
                var divisor: uint32 = 1
                main { if gate and (w > 0) { w *= 65535; return }; w /= divisor; halt }
                """;
            var build = Build(wide, "branch-kernel.act", source);
            int address = build.Map.Globals.Single(s => s.Name == "w").Address;
            int den = build.Map.Globals.Single(s => s.Name == "divisor").Address;
            foreach (var (id, gate, fault, expected) in new[] {
                ("multiply", true, false, 4294836225u), ("divide", false, false, 65535u), ("fault", false, true, 65535u) })
            {
                var (_, cpu) = Execute("branch-kernel-" + id, source, existing: build, executionTarget: wide,
                    inject: c => Set(c, build, "gate", gate) && c.TryWriteMemory(den, (byte)(fault ? 0 : 1)),
                    faultStart: fault ? source.IndexOf("/=", StringComparison.Ordinal) : null);
                for (int i = 0; i < 4; i++)
                    Require(cpu.ReadMemory(address + i) == (byte)(expected >> (8 * i)), $"{id}: wrong live w.");
                Console.WriteLine($"branch-kernel-{id} w={expected} {cpu.Status} measured={cpu.Instructions}/{cpu.Cycles} " +
                    $"program bound={build.Report.BoundedPathBound} sites={build.Report.Kernels!.Count}");
            }
        }

        private static void CheckGraphRejections()
        {
            var span = new SourceSpan(0, 1, 1, 1);
            var truth = new MirConstant(1, span, HirType.Bool);
            var word = new MirConstant(1, span);
            var halt = new MirHalt(span);
            var split = new MirTest(0, 1, 2, span);
            var left = new MirBlock(1, span);
            var right = new MirBlock(2, span);
            var join = new MirBlock(3, span);
            var jump = new MirJump(3, span);
            void Invalid(params MirInstruction[] schedule)
            {
                try { MirGraph.Create(schedule); }
                catch (InvalidOperationException failure) when (failure.Message.StartsWith("Invalid MIR graph:")) { return; }
                throw new InvalidOperationException("Malformed graph passed pre-emission validation.");
            }
            var counter = new HirSymbol(0,"private",false,null,span,HirType.UInt16) { Hidden=true };
            Invalid(new MirTripAdvance(counter,1,2,span),left,halt,right,halt);
            Invalid(new MirTripInit(counter,65537,1,2,3,4,span),new MirJump(1,span),left,halt);
            Invalid(new MirTripInit(counter,1,1,2,3,4,span),halt);
            Invalid(word);
            Invalid(halt, word, halt);
            Invalid(new MirJump(42, span));
            Invalid(truth, split, left, halt, left, halt);
            Invalid(word, split, left, halt, right, halt);
            Invalid(truth, split, left, word, jump, right, jump, join, new MirUnary("-", 3, span, HirType.Int16), halt);
            Invalid(truth, split, left, truth, jump, right, word, jump, join, new MirMerge(1, 3, 2, 6, span), halt);
            Invalid(truth, split, left, truth, jump, right, truth, jump, join, new MirMerge(1, 3, 7, 6, span), halt);
            Invalid(new MirUnary("-", 1, span, HirType.Int16), word, halt);
            Invalid(halt, left, halt);
            Invalid(truth, new MirBranch(0, true, 2, 1, span), left, halt, right, halt);
            Invalid(truth, word, new MirBinary("+", 0, 1, span, HirType.Int16), halt);
            Invalid(new MirConstant(65536, span, HirType.UInt16), halt);
            Console.WriteLine("PASS malformed MIR: terminators, target, duplicate ID, condition type, dominance, edge type/coverage, forward use and detached block.");
        }
    }
}
