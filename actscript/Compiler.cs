using System.Text.Json;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScript;

/// <summary>Standalone processor settings. ReservedTopBytes and StackBudgetBytes
/// exclude disjoint byte counts at the high end of RAM from the emitted image.</summary>
public sealed record ProcessorTarget(int RamBytes, int ReservedTopBytes, int StackBudgetBytes,
    string Isa = "1.1", string Optimization = "Balanced", string Protection = "Standard")
{
    public static ProcessorTarget Parse(string json) =>
        JsonSerializer.Deserialize<ProcessorTarget>(json, Artifacts.Json)
        ?? throw new JsonException("Expected a processor target object.");

    internal string? Validate()
    {
        if (Isa != "1.1" || Optimization != "Balanced" || Protection != "Standard")
            return "The standalone compiler supports ISA 1.1 with Balanced optimization and Standard protection.";
        if (RamBytes < AvmCpu.MinimumMemorySize || RamBytes > AvmCpu.AddressSpaceSize || RamBytes % 2 != 0)
            return "Installed RAM must be even and between 256 and 65536 bytes.";
        if (ReservedTopBytes < 0 || StackBudgetBytes < 0 || StackBudgetBytes % 2 != 0 ||
            (long)ReservedTopBytes + StackBudgetBytes > RamBytes)
            return "Top reservation and word-aligned stack budget must fit in installed RAM.";
        return null;
    }
}

public sealed record BuildResult(CompiledProgram? Artifact, IReadOnlyList<Diagnostic> Diagnostics);

public sealed record CompiledProgram(string Assembly, byte[] Avmi, SymbolMap Map,
    ResourceReport Report, string MapJson, string ReportJson, string ManifestJson,
    IReadOnlyList<MirInstruction> Mir, LirProgram Lir, MirGraph Graph);

public static class Compiler
{
    public static BuildResult Build(string sourceName, string source, ProcessorTarget target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (target.Validate() is string error)
            return new(null, [new("ACT-TARGET", error, new(0, 0, 1, 1))]);

        try
        {
            var (program, graph) = Frontend.Analyze(Frontend.Parse(source));
            var emission = Backend.Emit(program, graph, target);
            byte[] avmi = ProgramImageFile.Encode(emission.Image);
            var decoded = ProgramImageFile.Decode(avmi);
            if (decoded.Entry != emission.Image.Entry || !decoded.Memory.Span.SequenceEqual(emission.Image.Memory.Span))
                throw new ScriptError("ACT-BACKEND", "Serialized image differs from the assembled program.", program.MainSpan);

            var name = Artifacts.LogicalName(sourceName);
            var mapJson = program.HasSourceFlow ? Artifacts.Serialize(new
            {
                schema = 3, source = name, sourceSha256 = Artifacts.Hash(source),
                emission.Map.Entry, emission.Map.Globals, emission.Map.Locals, emission.Map.Ranges, emission.Map.ControlTargets
            }) : Artifacts.Serialize(new
            {
                schema = 2, source = name, sourceSha256 = Artifacts.Hash(source),
                emission.Map.Entry, emission.Map.Globals, emission.Map.Ranges, emission.Map.ControlTargets
            });
            var reportJson = Artifacts.Serialize(emission.Report);
            var manifest = Artifacts.Manifest(name, source, target, avmi, mapJson, emission.Assembly, reportJson);
            return new(new(emission.Assembly, avmi, emission.Map, emission.Report, mapJson, reportJson,
                manifest, emission.Mir, emission.Lir, graph), []);
        }
        catch (ScriptError failure)
        {
            return new(null, [failure.Diagnostic]);
        }
    }
}
