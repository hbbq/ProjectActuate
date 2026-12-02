using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using ProjectActuate.ActAsm;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private static readonly string FixtureDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static void Main(string[] args)
    {
        string? flowEvidence = null;
        if (args is ["--flow-evidence",var evidence]) { flowEvidence=evidence; args=[]; }
        (string? nativePath, string? widePath, string? arithmeticPath) = args switch
        {
            [] => ((string?)null, (string?)null, (string?)null),
            ["--slice-b-measurements", var path] => (path, null, null),
            ["--slice-c-measurements", var path] => (null, path, null),
            ["--slice-d-measurements", var path] => (null, null, path),
            _ => throw new ArgumentException("Expected --slice-b-measurements, --slice-c-measurements or --slice-d-measurements followed by an output CSV, or no arguments.")
        };
        var target = ProcessorTarget.Parse(File.ReadAllText(Path.Combine(FixtureDirectory, "processor.json")));
        Require(target == new ProcessorTarget(256, 2, 0), "Baseline processor fixture changed.");
        string source = File.ReadAllText(Path.Combine(FixtureDirectory, "result.act"));
        CompiledProgram primary = Build(target, "result.act", source);
        CheckPrimary(primary, target);
        CheckCompilerStages(target);
        CheckIdentity(primary, source, target);
        CheckCapacity(target);
        CheckSliceA(target);
        var native = new NativeOperatorChecks(target);
        native.Check();
        var wideTarget = ProcessorTarget.Parse(File.ReadAllText(Path.Combine(FixtureDirectory, "processor-wide.json")));
        Require(wideTarget == new ProcessorTarget(4096, 2, 0), "Wide processor fixture changed.");
        var wide = new WideValueChecks(wideTarget);
        wide.Check(target);
        var arithmetic = new WideArithmeticChecks(wideTarget);
        arithmetic.Check(target);
        new BlockChecks(target).Check(wideTarget);
        new FlowChecks(wideTarget,flowEvidence).Check();
        using JsonDocument cases = ReadJson("cases.json");
        JsonElement executions = cases.RootElement.GetProperty("execution");
        JsonElement diagnostics = cases.RootElement.GetProperty("diagnostics");
        foreach (var test in executions.EnumerateArray())
        {
            string name = Text(test, "name");
            CompiledProgram build = Build(target, "execution.act", Text(test, "source"));
            var (cpu, image) = Load(build, target);
            int address = Address(build, image, target, "result");
            Run(cpu, name);
            CheckWord(cpu, address, test.GetProperty("result").GetInt16(), name);
        }
        foreach (var test in diagnostics.EnumerateArray())
        {
            string name = Text(test, "name");
            Diagnostic error = Reject(target, name, Text(test, "source"), Text(test, "code"));
            if (test.TryGetProperty("line", out var line))
                Require(error.Span.Line == line.GetInt32(), $"{name}: unexpected diagnostic line {error.Span.Line}.");
            if (test.TryGetProperty("column", out var column))
                Require(error.Span.Column == column.GetInt32(), $"{name}: unexpected column {error.Span.Column}.");
            if (test.TryGetProperty("relatedLine", out var related))
                Require(error.Related?.Line == related.GetInt32(), $"{name}: missing related declaration.");
        }
        int keywordCount = CheckKeywords(target);
        Console.WriteLine($"PASS {executions.GetArrayLength()} additional executable cases, " +
            $"{diagnostics.GetArrayLength()} diagnostic fixtures and {keywordCount} reserved keywords.");
        CliChecks.Run();
        native.WriteMeasurements(nativePath);
        wide.WriteMeasurements(widePath);
        arithmetic.WriteMeasurements(arithmeticPath);
        Console.WriteLine("Standalone ActScript compiler checks passed.");
    }

    private static JsonDocument ReadJson(string name) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixtureDirectory, name)));

    private static string Text(JsonElement obj, string property) => obj.GetProperty(property).GetString()!;

    private static CompiledProgram Build(ProcessorTarget target, string name, string source)
    {
        var result = Compiler.Build(name, source, target);
        Require(result.Artifact is not null && result.Diagnostics.Count == 0,
            $"Expected success for {name}: {string.Join(", ", result.Diagnostics)}\n{source}");
        CompiledProgram build = result.Artifact!;
        Require(Artifacts.Verify(build.ManifestJson, name, source, target, build.Avmi, build.MapJson),
            $"Provenance verification failed for {name}.");
        return build;
    }

    private static Diagnostic Reject(ProcessorTarget target, string name, string source, string code)
    {
        var result = Compiler.Build("invalid.act", source, target);
        Require(result.Artifact is null, $"{name}: failed source returned a deployable artifact.");
        Diagnostic? error = result.Diagnostics.FirstOrDefault(d => d.Code == code);
        Require(error is not null, $"{name}: expected {code}, received {string.Join(", ", result.Diagnostics)}.");
        SourceSpan span = error!.Span;
        Require(span.Start >= 0 && span.Length >= 0 && span.Start <= source.Length - span.Length &&
            span.Line >= 1 && span.Column >= 1 && !string.IsNullOrWhiteSpace(error.Message),
            $"{name}: diagnostic has no valid source position or message.");
        return error;
    }

    private static (AvmCpu Cpu, ProgramImage Image) Load(CompiledProgram build, ProcessorTarget target)
    {
        ProgramImage image = ProgramImageFile.Decode(build.Avmi);
        var cpu = new AvmCpu(target.RamBytes);
        Require(cpu.LoadImage(image.Memory.Span, image.Entry) && cpu.PC == image.Entry &&
            cpu.Status == AvmStatus.Paused && cpu.Instructions == 0 && cpu.Cycles == 0,
            "Load did not put the real processor at the serialized entry.");
        return (cpu, image);
    }

    private static int Address(CompiledProgram build, ProgramImage image, ProcessorTarget target, string name)
    {
        var symbol = build.Map.Globals.Single(s => s.Name == name);
        int address = symbol.Address;
        Require(symbol.Type == "int16" && symbol.Width == 2 &&
            address >= 0 && (address & 1) == 0 && address + 2 <= image.Entry &&
            address + 2 <= target.RamBytes - target.ReservedTopBytes - target.StackBudgetBytes,
            $"{name} does not resolve to a complete aligned data word outside code and reservations.");
        return address;
    }

    private static void Run(AvmCpu cpu, string name)
    {
        Require(cpu.Run(), $"{name}: Run failed.");
        cpu.Execute(4096, 4096);
        Require(cpu.Status == AvmStatus.Halted && cpu.Fault is null && cpu.Instructions > 0 && cpu.Cycles > 0,
            $"{name}: bounded execution ended {cpu.Status} ({cpu.Fault}).");
    }

    private static void CheckWord(AvmCpu cpu, int address, short expected, string name)
    {
        ushort bits = unchecked((ushort)expected);
        byte low = cpu.ReadMemory(address);
        byte high = cpu.ReadMemory(address + 1);
        Require(low == (byte)bits && high == (byte)(bits >> 8),
            $"{name}: expected {expected} at {address:X4}, read {low:X2} {high:X2}.");
    }

    private static void CheckPrimary(CompiledProgram build, ProcessorTarget target)
    {
        var (cpu, image) = Load(build, target);
        var report = build.Report;
        int p = Address(build, image, target, "result");
        Require(image.Entry != 0 && image.Entry == report.Entry && image.Debug is null &&
            image.Entry == BinaryPrimitives.ReadUInt16LittleEndian(build.Avmi.AsSpan(8, 2)),
            "RC-001: independent data-first entry did not survive AVMI serialization.");
        Require(image.Entry == 6 && p == 0 && report.Instructions == 9 && report.Cycles == 14 &&
            report.CodeBytes == 32 && report.InitialImageBytes == 38 && build.Avmi.Length == 52 &&
            Convert.ToHexStringLower(SHA256.HashData(build.Avmi)) ==
                "56462d6cd022ff5dadfc722bda52ad5e41a0a40821f265e22b4822a120a54aa1",
            "RC-001 no longer matches the accepted serialized milestone 0.1 image.");
        CheckWord(cpu, p, 0, "RC-001 initial memory");
        Run(cpu, "RC-001");
        CheckWord(cpu, p, 30, "RC-001 final memory");
        Require(report.Instructions == (int)cpu.Instructions && report.Cycles == (int)cpu.Cycles,
            "Observed execution counters disagree with the exact straight-line resource report.");
        Require(report.InitialImageBytes == image.RequiredSpan && report.FileBytes == build.Avmi.Length &&
            report.FileBytes == 14 + image.RequiredSpan && report.GlobalBytes == 2 &&
            report.CodeBytes + report.GlobalBytes + report.LocalBytes + report.TemporaryBytes +
                report.PaddingBytes == image.RequiredSpan, "Resource sizes do not reconcile to serialized bytes.");
        Console.WriteLine($"RC-001 executed from entry {image.Entry:X4} to PC {cpu.PC:X4}, " +
            $"read {cpu.ReadMemory(p):X2} {cpu.ReadMemory(p + 1):X2} at {p:X4}, " +
            $"retired {cpu.Instructions} instructions and {cpu.Cycles} cycles.");
        Console.WriteLine($"Exact bytes: code {report.CodeBytes}, globals {report.GlobalBytes}, locals {report.LocalBytes}, " +
            $"temporaries {report.TemporaryBytes}, padding {report.PaddingBytes}, image {report.InitialImageBytes}, " +
            $"AVMI {report.FileBytes}; RAM {target.RamBytes}, reserved {target.ReservedTopBytes}.");
        cpu.Reset();
        Require(cpu.PC == image.Entry && cpu.Status == AvmStatus.Paused && cpu.Cycles == 0 && cpu.Instructions == 0,
            "RC-003: Reset did not restore CPU entry and counters.");
        CheckWord(cpu, p, 30, "RC-003 reset");
        Require(cpu.LoadImage(image.Memory.Span, image.Entry), "RC-003: reload failed.");
        CheckWord(cpu, p, 0, "RC-003 reload");

        // Inspect the exact path and stack high-water on a fresh run of the serialized image.
        var opcodes = new List<string>();
        int initialSp = cpu.SP, minSp = cpu.SP, codeBytes = 0;
        while (cpu.Status == AvmStatus.Paused && opcodes.Count < 4096)
        {
            int address = cpu.PC;
            AvmDecodedInstruction decoded = cpu.Decode(cpu.PC);
            Require(decoded.Valid && decoded.Definition is not null, $"Invalid decode at {address:X4}.");
            Console.WriteLine($"  {address:X4}  {decoded.Text}");
            opcodes.Add(decoded.Definition!.Name);
            codeBytes += decoded.Length;
            Require(cpu.Step(), $"Step failed at {address:X4}.");
            minSp = Math.Min(minSp, cpu.SP);
        }
        Require(cpu.Status == AvmStatus.Halted && opcodes[^1] == "HALT" && opcodes.Contains("ADD") &&
            opcodes.Contains("STWA") && !opcodes.Any(op => op is "CALL" or "CALLR" or "RET") &&
            codeBytes == report.CodeBytes && initialSp - minSp == 0 && report.StackBytes == 0,
            "RC-001: unexpected entry path, stack use or code extent.");
        CheckWord(cpu, p, 30, "RC-001 stepped");
        Console.WriteLine($"PASS RC-001/003 HALT, RAM 30 then 30 across reset, 0 on reload, stack high-water {initialSp - minSp}.");
    }

    private static void CheckIdentity(CompiledProgram primary, string source, ProcessorTarget target)
    {
        const string name = "result.act";
        CultureInfo previous = CultureInfo.CurrentCulture;
        CompiledProgram repeated;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            repeated = Build(target, name, source);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
        Require(repeated.Assembly == primary.Assembly && repeated.Avmi.SequenceEqual(primary.Avmi) &&
            repeated.ManifestJson == primary.ManifestJson && repeated.MapJson == primary.MapJson &&
            repeated.ReportJson == primary.ReportJson, "A repeated build changed canonical artifacts.");
        string shifted = "/// source positions shifted\n" + source;
        CompiledProgram changed = Build(target, name, shifted);
        Require(changed.Avmi.SequenceEqual(primary.Avmi) && changed.MapJson != primary.MapJson &&
            changed.ManifestJson != primary.ManifestJson, "A source-only change must preserve bytes and update map identity.");
        byte[] altered = (byte[])primary.Avmi.Clone();
        altered[^1] ^= 1;
        Require(!Artifacts.Verify(changed.ManifestJson, name, shifted, target, changed.Avmi, primary.MapJson) &&
            !Artifacts.Verify(primary.ManifestJson, name, shifted, target, primary.Avmi, primary.MapJson) &&
            !Artifacts.Verify(primary.ManifestJson, name, source, target, altered, primary.MapJson) &&
            !Artifacts.Verify(primary.ManifestJson, name, source, new ProcessorTarget(512, 2, 0),
                primary.Avmi, primary.MapJson), "Accepted stale map, source, target or image.");
        var reassembly = Assembler.Assemble("independent.asm", primary.Assembly, includeDebug: false);
        Require(reassembly.Diagnostics.Count == 0 && reassembly.Image is not null &&
            ProgramImageFile.Encode(reassembly.Image).SequenceEqual(primary.Avmi),
            "Independent ActASM assembly did not reproduce the serialized AVMI.");
        Console.WriteLine("PASS deterministic build, source/image/target/map identity, independent ActASM reassembly.");
    }

    private static void CheckCapacity(ProcessorTarget target)
    {
        string declarations = string.Join('\n', Enumerable.Range(0, 126).Select(i => $"var g{i}: int16 = {i}"));
        CompiledProgram fits = Build(target, "capacity.act", declarations + "\nmain {}");
        Require(fits.Map.Globals.Count == 126 && fits.Map.Globals.Select(g => g.Address).Distinct().Count() == 126 &&
            fits.Report.GlobalBytes == 252 && fits.Report.CodeBytes == 1 && fits.Report.InitialImageBytes == 253,
            "A 253-byte program with retained globals and HALT must fit before the reserved top word.");
        Diagnostic over = Reject(target, "255-byte image", declarations + "\nvar last: int16 = 0\nmain {}", "ACT-TARGET-FIT");
        Require(over.Message.Contains("255") && over.Message.Contains("254"), "Capacity diagnostic lacks required span or limit.");
        Console.WriteLine("PASS layout boundary: 253-byte image fits, 255-byte image exceeds the 254-byte limit.");
    }

    private static int CheckKeywords(ProcessorTarget target)
    {
        using JsonDocument register = ReadJson("contracts.json");
        JsonElement milestone = register.RootElement.GetProperty("milestone01");
        var active = register.RootElement.GetProperty("phase072Proposal").GetProperty("sliceA")
            .GetProperty("activeKeywords").EnumerateArray().Select(e => e.GetString()!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        active.UnionWith(register.RootElement.GetProperty("phase072Proposal").GetProperty("sliceB")
            .GetProperty("additionalActiveKeywords").EnumerateArray().Select(e => e.GetString()!));
        active.UnionWith(register.RootElement.GetProperty("phase072Proposal").GetProperty("sliceC")
            .GetProperty("types").EnumerateArray().Select(e => e.GetString()!));
        active.UnionWith(register.RootElement.GetProperty("phase073Proposal").GetProperty("sliceA")
            .GetProperty("activeKeywords").EnumerateArray().Select(e => e.GetString()!));
        active.UnionWith(register.RootElement.GetProperty("phase073Proposal").GetProperty("activeFlowKeywords").EnumerateArray().Select(e => e.GetString()!));
        int count = 0;
        foreach (var group in new[] { "activeKeywords", "deferredKeywords" })
        {
            foreach (var item in milestone.GetProperty(group).EnumerateArray())
            {
                string word = item.GetString()!.ToUpperInvariant();
                Reject(target, $"reserved {word}", $"main {{ var {word}: int16 = 1 }}",
                    active.Contains(word) ? "ACT-RESERVED" : "ACT-UNSUPPORTED");
                count++;
            }
        }
        return count;
    }

    private static void Require(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }
}
