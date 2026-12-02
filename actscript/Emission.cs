using System.Collections.Generic;
using System.Text.Json.Serialization;
using ProjectActuate.ActAsm;

namespace ProjectActuate.ActScript;

public sealed record GlobalLocation(string Name, string Label, int Address, int Width, string Type, SourceSpan Span);
public sealed record MappedRange(int Address, int Length, int AssemblyLine, string Kind, string Owner, SourceSpan? Source)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TerminalReason { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FlowRole { get; init; }
}
public sealed record ControlTarget(string Label, int Address, SourceSpan Source, string? ResultType, int? ResultRegister)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FlowRole { get; init; }
}
public sealed record LocalLocation(int SymbolId, int ScopeId, string Name, string Label, string Type,
    int Address, int Width, SourceSpan Source);
public sealed record UnavailableExecutionBound(string Reason, SourceSpan Source);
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
    public IReadOnlyList<LocalLocation> Locals { get; init; } = [];
}

/// <summary>Assembled image properties. Legacy path counts are available for proven straight-line execution.</summary>
public sealed record ResourceReport(int RamBytes, int ReservedTopBytes, int StackBudgetBytes, int StackBytes,
    int GlobalBytes, int LocalBytes, int TemporaryBytes, int TemporarySlots, int SpillStores,
    int PaddingBytes, int CodeBytes, int InitialImageBytes, int FileBytes, int FreeBytes, int Entry,
    int StaticInstructionCount, int? Cycles, IReadOnlyList<string> Registers,
    bool HasControlFlow, bool MayFault)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SourceFlow { get; init; }
    public int Schema => SourceFlow ? 4 : Kernels is null ? 2 : 3;
    public int? Instructions => Cycles.HasValue ? StaticInstructionCount : null;
    public string MetricBasis => SourceFlow
        ? "Exact assembled footprint. Path bounds assume execution from entry, ISA 1.1 timings and unmodified code, PC and working registers." + (IterationBounds == null ? "" : " Counted proofs require unmodified compiler-owned loop state.") + " Each HALT ends its path. Actual costs depend on the input."
        : (Kernels, Cycles.HasValue) switch
    {
        (not null, _) => "Exact assembled layout. Loop counts apply when the header is reached. " +
            "Execution bounds assume the declared entry, fixed ISA timings and no external change to code, PC or running registers. " +
            "Actual retirement, cycles and accessed scratch depend on the input path.",
        (_, true) => "Exact assembled layout and ISA cost from entry through HALT.",
        _ => "Exact assembled layout. Retired instructions, cycles and terminal state require a named execution."
    };
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UnavailableExecutionBound? UnavailableBound { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int HiddenLocalBytes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IterationBound>? IterationBounds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WideExecutionBound? CountedPathBound { get; init; }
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

public sealed record IterationBound(SourceSpan Source, string Iterations);
public sealed record WideExecutionBound(string Instructions, string Cycles);
