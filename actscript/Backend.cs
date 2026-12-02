using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScript;

internal static class Backend
{
    private static readonly IReadOnlyDictionary<string, AvmInstructionDefinition> Definitions =
        AvmInstructionSet.Definitions.ToDictionary(op => op.Name, StringComparer.Ordinal);

    private sealed record Line(string Text, string Kind, string Owner, SourceSpan? Source,
        LirInstruction? Instruction = null);

    private sealed record Slot(long Address, int Width, string Label, HirSymbol? Symbol);

    private static List<Slot> PlanData(HirProgram program, int temporarySlots, out long end)
    {
        var slots = new List<Slot>();
        long cursor = 0;
        void Place(string label, int width, HirSymbol? symbol)
        {
            if (width > 1 && (cursor & 1) != 0)
                cursor++;
            slots.Add(new(cursor, width, label, symbol));
            cursor += width;
        }
        foreach (var symbol in program.Symbols)
        {
            if (!symbol.IsConst)
                Place(LirLowering.SymbolLabel(symbol), symbol.Type.ByteWidth(), symbol);
        }
        for (int i = 0; i < temporarySlots; i++)
            Place(LirLowering.TempLabel(i), 2, null);
        end = cursor;
        return slots;
    }

    internal static Emission Emit(HirProgram program, MirGraph graph, ProcessorTarget target)
    {
        var mir = graph.Instructions;
        var lir = new LirLowering().Lower(graph);
        var slots = PlanData(program, lir.TemporarySlots, out long dataBytes);
        long codeBytes = lir.Instructions.Sum(op => (long)Definitions[op.Opcode.ToString()].Length);
        long span = dataBytes + codeBytes;
        int limit = target.RamBytes - target.ReservedTopBytes - target.StackBudgetBytes;
        if (span > limit)
            throw new ScriptError("ACT-TARGET-FIT",
                FormattableString.Invariant($"Layout requires {span} bytes. The target allows {limit} bytes for the initial image."), program.MainSpan);

        var lines = WriteAssembly(program, lir, slots);
        string assembly = string.Join('\n', lines.Select(line => line.Text)) + "\n";
        AssemblyResult result = Assembler.Assemble("program.asm", assembly, readInclude: null, includeDebug: true);
        if (result.Diagnostics.Count != 0)
        {
            AssemblyDiagnostic first = result.Diagnostics[0];
            var origin = first.Line > 0 && first.Line <= lines.Count ? lines[first.Line - 1].Source : null;
            throw new ScriptError("ACT-BACKEND", FormattableString.Invariant(
                $"Generated ActASM line {first.Line}, column {first.Column}: {first.Message}"), origin ?? program.MainSpan);
        }
        ProgramImage image = result.Image ?? throw new InvalidOperationException("Assembler returned no image or diagnostic.");
        if (image.RequiredSpan != span || image.Entry != dataBytes)
            throw new InvalidOperationException("Assembled image span or entry differs from the planned layout.");

        bool hasControlFlow = lir.Instructions.Any(op => op.IsBranch);
        bool mayFault = lir.Instructions.Any(op => op.MayFault);
        var map = ReadMap(slots, lines, image, lir, !hasControlFlow && !mayFault, out int? cycles);
        int globals = map.Globals.Sum(location => location.Width);
        int locals = slots.Where(slot => slot.Symbol is { IsGlobal: false }).Sum(slot => slot.Width);
        int temporaries = 2 * lir.TemporarySlots;
        int padding = checked((int)dataBytes) - globals - locals - temporaries;
        var registers = lir.Instructions.Aggregate(WordRegisters.None, (used, op) => used | op.Reads | op.Writes);
        var report = new ResourceReport(target.RamBytes, target.ReservedTopBytes, target.StackBudgetBytes,
            StackBytes: 0, GlobalBytes: globals, LocalBytes: locals,
            TemporaryBytes: temporaries, TemporarySlots: lir.TemporarySlots, SpillStores: lir.SpillStores,
            PaddingBytes: padding, CodeBytes: (int)codeBytes, InitialImageBytes: image.RequiredSpan,
            FileBytes: ProgramImageFile.HeaderSize + image.RequiredSpan, FreeBytes: limit - image.RequiredSpan,
            Entry: image.Entry, StaticInstructionCount: lir.Instructions.Count, Cycles: cycles,
            Registers: Enum.GetValues<WordRegisters>().Where(r => r != WordRegisters.None && registers.HasFlag(r))
                .Select(r => r.ToString()).ToArray(),
            HasControlFlow: hasControlFlow, MayFault: mayFault) { SourceFlow = program.HasSourceFlow, HiddenLocalBytes = slots.Where(s => s.Symbol?.Hidden == true).Sum(s => s.Width) };
        if (report.SourceFlow || program.Symbols.Any(symbol => symbol.Type.ByteWidth() > 2) ||
            mir.OfType<MirWord>().Any(value => value.Type.ByteWidth() > 2))
            report = PathCosts.Analyze(report, lir, map, image, Definitions);
        if (lir.Trips.Count > 0) report = TripCosts.Analyze(report,lir,Definitions);
        return new(mir, lir, assembly, image, map, report);
    }

    private static List<Line> WriteAssembly(HirProgram program, LirProgram lir, IReadOnlyList<Slot> slots)
    {
        var lines = new List<Line> {
            new(".entry as_main", "entry", "main", program.MainSpan),
            new(".align 2", "padding", "layout", null),
        };
        long cursor = 0;
        foreach (var slot in slots)
        {
            if (cursor != slot.Address)
                lines.Add(new(".align 2", "padding", "layout", null));
            var symbol = slot.Symbol;
            string kind = symbol is null ? "temporary" : symbol.IsGlobal ? "global" : "local";
            string data = FormattableString.Invariant($".space {slot.Width}");
            if (symbol is { IsGlobal: true })
            {
                var initial = symbol.InitialValue!.Value;
                if (slot.Width <= 2)
                    data = (slot.Width == 1 ? ".byte " : ".word ") + initial.ToString(CultureInfo.InvariantCulture);
                else
                {
                    // ActASM accepts signed 64-bit expressions. Emit one bounded
                    // operand per limb so the entire uint64 domain is representable.
                    var words = Enumerable.Range(0, slot.Width / 2)
                        .Select(i => unchecked((ushort)(initial >> (16 * i))).ToString(CultureInfo.InvariantCulture));
                    data = ".word " + string.Join(", ", words);
                }
            }
            lines.Add(new($"{slot.Label}: {data}", kind, symbol?.Name ?? slot.Label, symbol?.Span));
            cursor = slot.Address + slot.Width;
        }
        lines.Add(new("as_main:", "entry", "main", program.MainSpan));
        var labels = lir.Labels.ToLookup(label => label.InstructionIndex);
        for (int i = 0; i < lir.Instructions.Count; i++)
        {
            foreach (var label in labels[i])
                lines.Add(new(label.Name + ":", "label", label.Name, label.Span));
            var op = lir.Instructions[i];
            lines.Add(new(op.ToAssembly(), "instruction", op.Exit?.ToString().ToLowerInvariant() ?? "main", op.Span, op));
        }
        return lines;
    }

    private static SymbolMap ReadMap(IReadOnlyList<Slot> slots, IReadOnlyList<Line> lines, ProgramImage image,
        LirProgram lir, bool exactPath, out int? cycles)
    {
        var instructionAddresses = new List<int>(lir.Instructions.Count);
        cycles = exactPath ? 0 : null;
        int cursor = 0;
        var debug = image.Debug ?? throw new InvalidOperationException("Missing ActASM debug map.");
        var labels = debug.Symbols.Where(symbol => symbol.IsLabel).ToDictionary(symbol => symbol.Name, StringComparer.Ordinal);
        var storage = slots.ToDictionary(slot => slot.Label, StringComparer.Ordinal);
        var ranges = new List<MappedRange>();
        foreach (var entry in debug.Entries)
        {
            Line line = lines[entry.Line - 1];
            if (entry.Address != cursor || entry.IsInstruction != (line.Instruction is not null))
                throw new InvalidOperationException("ActASM map does not cover the expected contiguous range.");
            if (line.Kind == "padding" && (entry.Length != 1 || (cursor & 1) == 0 || image.Memory.Span[cursor] != 0))
                throw new InvalidOperationException("Word alignment must emit one zero byte at an odd address.");
            if (line.Instruction is { } instruction)
            {
                var decoded = AvmInstructionSet.Decode(image.Memory.Span, entry.Address);
                int accessWidth = instruction.Opcode switch
                {
                    LirOpcode.LDWA or LirOpcode.STWA => 2,
                    LirOpcode.LDBA or LirOpcode.STBA => 1,
                    _ => 0
                };
                int offset = instruction.ByteOffset;
                if (accessWidth > 0 && (instruction.Label is null ||
                    !storage.TryGetValue(instruction.Label, out var slot) ||
                    offset < 0 || offset > slot.Width - accessWidth || offset % accessWidth != 0))
                    throw new InvalidOperationException("LIR accesses storage outside its planned slot or limb.");
                if (accessWidth == 0 && offset != 0)
                    throw new InvalidOperationException("Only a data access may specify a slot offset.");
                string? word = instruction.Opcode switch
                {
                    LirOpcode.MOVI => FormattableString.Invariant($"0x{unchecked((ushort)instruction.Immediate):X4}"),
                    _ when instruction.Label is not null
                        => FormattableString.Invariant($"0x{labels[instruction.Label!].Value + offset:X4}"),
                    _ => null,
                };
                if (!decoded.Valid || decoded.Length != entry.Length || decoded.Text != instruction.ToAssembly(word))
                    throw new InvalidOperationException("Assembled instruction differs from LIR or map.");
                if (instructionAddresses.Count == 0 && entry.Address != image.Entry)
                    throw new InvalidOperationException("Program entry does not point to the first instruction of main.");
                instructionAddresses.Add(entry.Address);
                if (exactPath) cycles += decoded.Cycles;
            }
            ranges.Add(new(entry.Address, entry.Length, entry.Line, line.Kind, line.Owner, line.Source)
            {
                FlowRole = line.Instruction?.FlowRole,
                TerminalReason = line.Instruction?.Exit == MainExit.InvalidRangeStep ? "InvalidRangeStep" : null
            });
            cursor += entry.Length;
        }
        if (cursor != image.RequiredSpan || instructionAddresses.Count == 0 ||
            instructionAddresses.Count != lir.Instructions.Count)
            throw new InvalidOperationException("Incomplete image coverage.");

        var branchTargets = new HashSet<string>(StringComparer.Ordinal);
        var controlTargets = new List<ControlTarget>(lir.Labels.Count);
        foreach (var label in lir.Labels)
        {
            if (!branchTargets.Add(label.Name) || (uint)label.InstructionIndex >= (uint)instructionAddresses.Count ||
                !labels.TryGetValue(label.Name, out var symbol) || symbol.Value != instructionAddresses[label.InstructionIndex])
                throw new InvalidOperationException("Private label does not resolve to its intended instruction boundary.");
            controlTargets.Add(new(label.Name, instructionAddresses[label.InstructionIndex], label.Span,
                label.ResultType?.Spelling(), label.ResultRegister) { FlowRole=label.FlowRole });
        }
        if (lir.Instructions.Any(op => op.IsBranch && (op.Label is null || !branchTargets.Contains(op.Label))))
            throw new InvalidOperationException("Control transfer targets an unknown private label.");

        var globals = new List<GlobalLocation>();
        var locals = new List<LocalLocation>();
        foreach (var slot in slots)
        {
            int address = checked((int)labels[slot.Label].Value);
            var data = debug.FindAt(address);
            if (address != slot.Address || address % Math.Min(2, slot.Width) != 0 || address + slot.Width > image.Entry ||
                data is not { IsInstruction: false } || data.Length != slot.Width || data.Address != address ||
                lines[data.Line - 1].Owner != (slot.Symbol?.Name ?? slot.Label))
                throw new InvalidOperationException("Assembled storage differs from its planned address, width or owner.");
            Int128 expected = slot.Symbol?.InitialValue ?? 0;
            var bytes = image.Memory.Span.Slice(address, slot.Width);
            for (int i = 0; i < bytes.Length; i++)
                if (bytes[i] != unchecked((byte)(expected >> (8 * i))))
                    throw new InvalidOperationException("Assembled storage differs from its planned initial bytes.");
            if (slot.Symbol is { IsGlobal: true } symbol)
                globals.Add(new(symbol.Name, slot.Label, address, slot.Width, symbol.Type.Spelling(), symbol.Span));
            else if (slot.Symbol is { } local)
                locals.Add(new(local.Id, local.ScopeId, local.Name, slot.Label, local.Type.Spelling(),
                    address, slot.Width, local.Span));
        }
        return new(image.Entry, globals.AsReadOnly(), ranges.AsReadOnly())
        {
            ControlTargets = controlTargets.AsReadOnly(), Locals = locals.AsReadOnly()
        };
    }
}
