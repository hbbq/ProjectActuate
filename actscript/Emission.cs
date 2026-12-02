using System.Collections.Generic;
using System.Text.Json.Serialization;
using ProjectActuate.ActAsm;

namespace ProjectActuate.ActScript;

public sealed record GlobalLocation(string Name, string Label, int Address, int Width, string Type, SourceSpan Span);
public sealed record MappedRange(int Address, int Length, int AssemblyLine, string Kind, string Owner, SourceSpan? Source);
public sealed record ControlTarget(string Label, int Address, SourceSpan Source, string? ResultType, int? ResultRegister);
public sealed record ExecutionUpperBound(int Instructions, int Cycles);
/// <summary>Start and End delimit the emitted operation in RAM, excluding End.
/// Header and Latch identify its counted loop. Iterations applies on entry to Header.
/// ScratchBytes counts distinct temporary bytes referenced in this site's instructions.</summary>
public sealed record KernelResources(string Operator, string Type, SourceSpan Source, int Start, int Header,
    int Latch, int End, int Iterations, int CodeBytes, int StaticInstructions, int ScratchBytes,
    ExecutionUpperBound IterationUpperBound, ExecutionUpperBound SiteUpperBound);
public sealed record SymbolMap(int Entry, IReadOnlyList<GlobalLocation> Globals, IReadOnlyList<MappedRange> Ranges)
{
    public IReadOnlyList<ControlTarget> ControlTargets { get; init; } = [];
}

/// <summary>Assembled image properties. Legacy path counts are available for proven straight-line execution.</summary>
public sealed record ResourceReport(int RamBytes, int ReservedTopBytes, int StackBudgetBytes, int StackBytes,
    int GlobalBytes, int LocalBytes, int TemporaryBytes, int TemporarySlots, int SpillStores,
    int PaddingBytes, int CodeBytes, int InitialImageBytes, int FileBytes, int FreeBytes, int Entry,
    int StaticInstructionCount, int? Cycles, IReadOnlyList<string> Registers,
    bool HasControlFlow, bool MayFault)
{
    public int Schema => Kernels is null ? 2 : 3;
    public int? Instructions => Cycles.HasValue ? StaticInstructionCount : null;
    public string MetricBasis => (Kernels, Cycles.HasValue) switch
    {
        (not null, _) => "Exact assembled layout. Loop counts apply when the header is reached. " +
            "Execution bounds assume the declared entry, fixed ISA timings and no external change to code, PC or running registers. " +
            "Actual retirement, cycles and accessed scratch depend on the input path.",
        (_, true) => "Exact assembled layout and ISA cost from entry through HALT.",
        _ => "Exact assembled layout. Retired instructions, cycles and terminal state require a named execution."
    };
    public string Lowering { get; init; } = "Native scalar expressions, private labels and static word spills.";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExecutionUpperBound? ForwardPathBound { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExecutionUpperBound? BoundedPathBound { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<KernelResources>? Kernels { get; init; }
}

public sealed record Emission(IReadOnlyList<MirInstruction> Mir, LirProgram Lir, string Assembly,
    ProgramImage Image, SymbolMap Map, ResourceReport Report);
