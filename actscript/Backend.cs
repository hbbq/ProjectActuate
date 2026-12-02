using System;
using System.Buffers.Binary;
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

    internal static Emission Emit(HirProgram program, ProcessorTarget target)
    {
        var mir = MirLowering.Lower(program);
        var lir = new LirLowering().Lower(mir);
        // All data objects are words placed consecutively at zero. No gaps or
        // padding are necessary. Check the target before asking ActASM to place bytes.
        long dataBytes = 2L * (program.Symbols.Count + (long)lir.TemporarySlots);
        long codeBytes = lir.Instructions.Sum(op => (long)Definitions[op.Opcode.ToString()].Length);
        long span = dataBytes + codeBytes;
        int limit = target.RamBytes - target.ReservedTopBytes - target.StackBudgetBytes;
        if (span > limit)
            throw new ScriptError("ACT-TARGET-FIT",
                FormattableString.Invariant($"Layout requires {span} bytes. The target allows {limit} bytes for the initial image."), program.MainSpan);

        var lines = WriteAssembly(program, lir);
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

        var map = ReadMap(program, lines, image, out int instructions, out int cycles);
        if (instructions != lir.Instructions.Count)
            throw new InvalidOperationException("Decoded instruction count differs from LIR.");
        int globals = 2 * map.Globals.Count;
        var registers = lir.Instructions.Aggregate(WordRegisters.None, (used, op) => used | op.Reads | op.Writes);
        var report = new ResourceReport(target.RamBytes, target.ReservedTopBytes, target.StackBudgetBytes,
            StackBytes: 0, GlobalBytes: globals, LocalBytes: 2 * program.Symbols.Count - globals,
            TemporaryBytes: 2 * lir.TemporarySlots, TemporarySlots: lir.TemporarySlots, SpillStores: lir.SpillStores,
            PaddingBytes: 0, CodeBytes: (int)codeBytes, InitialImageBytes: image.RequiredSpan,
            FileBytes: ProgramImageFile.HeaderSize + image.RequiredSpan, FreeBytes: limit - image.RequiredSpan,
            Entry: image.Entry, Instructions: instructions, Cycles: cycles,
            Registers: new[] { WordRegisters.R0, WordRegisters.R1 }.Where(r => registers.HasFlag(r)).Select(r => r.ToString()).ToArray());
        return new(mir, lir, assembly, image, map, report);
    }

    private static List<Line> WriteAssembly(HirProgram program, LirProgram lir)
    {
        var lines = new List<Line> {
            new(".entry as_main", "entry", "main", program.MainSpan),
            new(".align 2", "padding", "layout", null),
        };
        foreach (var symbol in program.Symbols)
        {
            string label = LirLowering.SymbolLabel(symbol);
            string data = symbol.IsGlobal
                ? ".word " + symbol.InitialValue!.Value.ToString(CultureInfo.InvariantCulture)
                : ".space 2";
            lines.Add(new($"{label}: {data}", symbol.IsGlobal ? "global" : "local", symbol.Name, symbol.Span));
        }
        for (int i = 0; i < lir.TemporarySlots; i++)
        {
            string label = LirLowering.TempLabel(i);
            lines.Add(new($"{label}: .space 2", "temporary", label, null));
        }
        lines.Add(new("as_main:", "entry", "main", program.MainSpan));
        foreach (var op in lir.Instructions)
            lines.Add(new(op.ToAssembly(), "instruction", "main", op.Span, op));
        return lines;
    }

    private static SymbolMap ReadMap(HirProgram program, IReadOnlyList<Line> lines, ProgramImage image,
        out int instructions, out int cycles)
    {
        instructions = 0;
        cycles = 0;
        int cursor = 0;
        var debug = image.Debug ?? throw new InvalidOperationException("Missing ActASM debug map.");
        var labels = debug.Symbols.Where(symbol => symbol.IsLabel).ToDictionary(symbol => symbol.Name, StringComparer.Ordinal);
        var ranges = new List<MappedRange>();
        foreach (var entry in debug.Entries)
        {
            Line line = lines[entry.Line - 1];
            if (entry.Address != cursor || entry.IsInstruction != (line.Instruction is not null))
                throw new InvalidOperationException("ActASM map does not cover the expected contiguous range.");
            if (line.Instruction is { } instruction)
            {
                var decoded = AvmInstructionSet.Decode(image.Memory.Span, entry.Address);
                string? word = instruction.Opcode switch
                {
                    LirOpcode.MOVI => FormattableString.Invariant($"0x{unchecked((ushort)instruction.Immediate):X4}"),
                    LirOpcode.LDWA or LirOpcode.STWA => FormattableString.Invariant($"0x{labels[instruction.Label!].Value:X4}"),
                    _ => null,
                };
                if (!decoded.Valid || decoded.Length != entry.Length || decoded.Text != instruction.ToAssembly(word))
                    throw new InvalidOperationException("Assembled instruction differs from LIR or map.");
                if (instructions == 0 && entry.Address != image.Entry)
                    throw new InvalidOperationException("Program entry does not point to the first instruction of main.");
                instructions++;
                cycles += decoded.Cycles;
            }
            ranges.Add(new(entry.Address, entry.Length, entry.Line, line.Kind, line.Owner, line.Source));
            cursor += entry.Length;
        }
        if (cursor != image.RequiredSpan || instructions == 0)
            throw new InvalidOperationException("Incomplete image coverage.");

        var globals = new List<GlobalLocation>();
        foreach (var symbol in program.Symbols.Where(symbol => symbol.IsGlobal))
        {
            string label = LirLowering.SymbolLabel(symbol);
            int address = checked((int)labels[label].Value);
            var data = debug.FindAt(address);
            if (address % 2 != 0 || address + 2 > image.Entry || data is not { IsInstruction: false, Length: 2 } ||
                data.Address != address || lines[data.Line - 1].Owner != symbol.Name)
                throw new InvalidOperationException("Global label must identify its aligned two-byte data word.");
            if (BinaryPrimitives.ReadInt16LittleEndian(image.Memory.Span.Slice(address, 2)) != symbol.InitialValue)
                throw new InvalidOperationException("Assembled global word differs from its static initializer.");
            globals.Add(new(symbol.Name, label, address, 2, "int16", symbol.Span));
        }
        return new(image.Entry, globals.AsReadOnly(), ranges.AsReadOnly());
    }
}
