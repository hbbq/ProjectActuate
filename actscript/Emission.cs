using System.Collections.Generic;
using ProjectActuate.ActAsm;

namespace ProjectActuate.ActScript;

public sealed record GlobalLocation(string Name, string Label, int Address, int Width, string Type, SourceSpan Span);
public sealed record MappedRange(int Address, int Length, int AssemblyLine, string Kind, string Owner, SourceSpan? Source);
public sealed record SymbolMap(int Entry, IReadOnlyList<GlobalLocation> Globals, IReadOnlyList<MappedRange> Ranges);

/// <summary>Exact properties of the built image and its single straight-line execution path.</summary>
public sealed record ResourceReport(int RamBytes, int ReservedTopBytes, int StackBudgetBytes, int StackBytes,
    int GlobalBytes, int LocalBytes, int TemporaryBytes, int TemporarySlots, int SpillStores,
    int PaddingBytes, int CodeBytes, int InitialImageBytes, int FileBytes, int FreeBytes, int Entry,
    int Instructions, int Cycles, IReadOnlyList<string> Registers)
{
    public string MetricBasis => "Exact image layout and ISA costs for one straight-line path to HALT.";
    public string Lowering => "Left-to-right int16 operations, R0/R1 with static spill slots, no optional folding.";
}

public sealed record Emission(IReadOnlyList<MirInstruction> Mir, LirProgram Lir, string Assembly,
    ProgramImage Image, SymbolMap Map, ResourceReport Report);
