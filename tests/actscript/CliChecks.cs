using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ProjectActuate.ActAsm;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static class CliChecks
{
    private static readonly string[] Files =
        ["program.avmi", "program.asm", "symbols.map.json", "build.json", "report.json"];

    internal static void ReassembleFlow(IReadOnlyDictionary<string, byte[]> listings)
    {
        var scratch = Directory.CreateTempSubdirectory("ProjectActuate-FlowReassembly-");
        try
        {
            string listing = Path.Combine(scratch.FullName, "flow.asm");
            string output = Path.Combine(scratch.FullName, "flow.avmi");
            foreach (var (assembly, expected) in listings)
            {
                File.WriteAllText(listing, assembly);
                RunTool(scratch.FullName, "ActAsmCli", 0, "assemble", listing, "-o", output, "--image");
                Require(File.ReadAllBytes(output).AsSpan().SequenceEqual(expected), "Flow CLI reassembly differs.");
            }
            Console.WriteLine($"PASS independent ActASM CLI reassembly of {listings.Count} distinct flow listings.");
        }
        finally { scratch.Delete(true); }
    }

    internal static void Run()
    {
        var scratch = Directory.CreateTempSubdirectory("ProjectActuate-ActScriptChecks-");
        try
        {
            string first = CopyInputs(scratch.FullName, "first checkout");
            string second = CopyInputs(scratch.FullName, "second checkout");
            string build = SuccessfulBuild(first);
            string repeated = SuccessfulBuild(second);
            CheckPublishedRam(first, build);
            foreach (string file in Files)
                Compare(Path.Combine(build, file), Path.Combine(repeated, file));

            string reassembled = Path.Combine(scratch.FullName, "independent.avmi");
            RunTool(build, "ActAsmCli", 0, "assemble", Path.Combine(build, "program.asm"), "-o", reassembled, "--image");
            Compare(Path.Combine(build, "program.avmi"), reassembled);

            string source = Path.Combine(first, "result.act");
            string target = Path.Combine(first, "processor.json");
            string output = Path.Combine(first, "output");
            byte[] originalSource = File.ReadAllBytes(source);
            byte[] originalTarget = File.ReadAllBytes(target);
            File.WriteAllText(source, "main { missing = 1 }");
            string diagnostic = Compile(first, 1);
            Require(diagnostic.Contains("ACT-NAME") && diagnostic.Contains("(1,8)"),
                $"Missing positioned CLI diagnostic: {diagnostic}");
            ReadStatus(output, "failed");
            // The old snapshot remains independently addressable. There is no current executable.
            foreach (string file in Files)
                Compare(Path.Combine(build, file), Path.Combine(repeated, file));
            Require(Directory.GetDirectories(Path.Combine(output, "builds")).Length == 1,
                "The failed attempt published another build.");

            File.WriteAllBytes(source, originalSource);
            File.WriteAllText(target, "{");
            Compile(first, 1);
            ReadStatus(output, "failed");
            File.WriteAllText(target, """{"ramBytes":255,"reservedTopBytes":2,"stackBudgetBytes":0}""");
            Require(Compile(first, 1).Contains("ACT-TARGET"), "Invalid installed RAM needs a target diagnostic.");
            ReadStatus(output, "failed");
            File.WriteAllBytes(target, originalTarget);
            File.WriteAllBytes(source, [0xff]);
            Compile(first, 1);
            ReadStatus(output, "failed");
            File.WriteAllBytes(source, originalSource);
            Require(SuccessfulBuild(first) == build, "Retry of the same inputs should select the original build.");

            using (var competingWriter = new FileStream(Path.Combine(output, ".actscript.lock"),
                       FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Compile(first, 1);
                Require(ReadStatus(output, "success") == build, "A competing build changed the selected snapshot.");
            }
            Require(SuccessfulBuild(first) == build, "A build after lock release should succeed.");
            Console.WriteLine("PASS published AVMI and map resolve live RAM, five identical artifacts across working directories, independent ActASM CLI reassembly, failed publication, retry and competing writer.");
            CheckNumericPublication(first, second, reassembled);
            CheckOperatorPublication(first, second, reassembled);
            CheckWidePublication(first, second, reassembled, """
                var tag: uint8 = 165
                var x: uint64 = 0x1234_8000_FFFF_FFFF
                var n: uint32 = 16
                main { x += 0x1_0000_0001; x >>= n }
                """, [0, 0, 0x02, 0x80, 0x34, 0x12, 0, 0]);
            const string kernels = """
                var tag: uint8 = 165
                var x: uint64 = 0x1_0000_0003
                var n: uint64 = 65536
                main { x *= 0x1_0000_0001; x /= n }
                """;
            CheckWidePublication(first, second, reassembled, kernels, [0, 0, 4, 0, 0, 0, 0, 0]);
            CheckPublishedKernelFault(first, kernels);
            CheckBlockPublication(first, second, reassembled);
            CheckBlockPublication(first, second, reassembled, "let t = 9; goto ok; halt; ok:");
            CheckBlockPublication(first, second, reassembled, "let t = match g { case true { 9 } default { 77 } }");
            CheckBlockPublication(first, second, reassembled, "let t = 9; repeat 1 { break }");
            CheckBlockPublication(first, second, reassembled, "let t = 9; loop { break }");
            CheckBlockPublication(first, second, reassembled, "let t = if g { 9 } else { 77 }");
        }
        finally
        {
            // Delete only the newly created child of the system temp directory.
            string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            if (scratch.Parent?.FullName == parent && scratch.Name.StartsWith("ProjectActuate-ActScriptChecks-", StringComparison.Ordinal))
                scratch.Delete(recursive: true);
        }
    }

    private static void CheckBlockPublication(string first, string second, string reassembled, string selected = "let t = 9")
    {
        string source = """
            var r: int16 = 0
            var g: bool = false
            main {
                if g { let t = 9; r = t; return } else { let T = 4; r = T }
                halt
            }
            """;
        source = source.Replace("let t = 9", selected, StringComparison.Ordinal);
        const string targetJson = """{"ramBytes":256,"reservedTopBytes":2,"stackBudgetBytes":0}""";
        foreach (var directory in new[] { first, second })
        {
            File.WriteAllText(Path.Combine(directory, "result.act"), source);
            File.WriteAllText(Path.Combine(directory, "processor.json"), targetJson);
        }
        string snapshot = SuccessfulBuild(first);
        string repeated = SuccessfulBuild(second);
        foreach (string file in Files) Compare(Path.Combine(snapshot, file), Path.Combine(repeated, file));
        RunTool(snapshot, "ActAsmCli", 0, "assemble", Path.Combine(snapshot, "program.asm"), "-o", reassembled, "--image");
        Compare(Path.Combine(snapshot, "program.avmi"), reassembled);
        byte[] imageBytes = File.ReadAllBytes(reassembled);
        var image = ProgramImageFile.Decode(imageBytes);
        var target = ProcessorTarget.Parse(targetJson);
        string manifest = File.ReadAllText(Path.Combine(snapshot, "build.json"));
        string map = File.ReadAllText(Path.Combine(snapshot, "symbols.map.json"));
        Require(Artifacts.Verify(manifest, "result.act", source, target, imageBytes, map) &&
            !Artifacts.Verify(manifest, "result.act", source + "\n", target, imageBytes, map) &&
            !Artifacts.Verify(manifest, "result.act", source, target with { ReservedTopBytes = 4 }, imageBytes, map) &&
            !Artifacts.Verify(manifest, "result.act", source, target, imageBytes[..^1], map) &&
            !Artifacts.Verify(manifest, "result.act", source, target, imageBytes, map + " "),
            "Branch publication accepted a mismatched input or map.");
        using var identity = JsonDocument.Parse(manifest);
        foreach (var (file, key) in new[] { ("report.json", "reportSha256"), ("program.asm", "assemblySha256") })
        {
            var bytes = File.ReadAllBytes(Path.Combine(snapshot, file));
            Require(Convert.ToHexStringLower(SHA256.HashData(bytes)) == identity.RootElement.GetProperty(key).GetString(),
                $"{file} has the wrong identity.");
        }
        using var external = JsonDocument.Parse(map);
        var locals = external.RootElement.GetProperty("locals").EnumerateArray().Where(l => string.Equals(l.GetProperty("name").GetString(),"t",StringComparison.OrdinalIgnoreCase)).ToArray();
        Require(external.RootElement.GetProperty("schema").GetInt32() == 3 && locals.Length == 2 &&
            locals[0].GetProperty("scopeId").GetInt32() != locals[1].GetProperty("scopeId").GetInt32(),
            "Published lexical scopes are missing.");
        var addresses = external.RootElement.GetProperty("globals").EnumerateArray().ToDictionary(
            field => field.GetProperty("name").GetString()!, field => field.GetProperty("address").GetInt32());
        foreach (byte guard in new byte[] { 0, 1 })
        {
            var cpu = new AvmCpu(target.RamBytes);
            Require(cpu.LoadImage(image.Memory.Span, image.Entry) && cpu.TryWriteMemory(addresses["g"], guard) &&
                cpu.Run(), "Cannot start independently reassembled branch image.");
            cpu.Execute(1024, 1024);
            var stop = external.RootElement.GetProperty("ranges").EnumerateArray()
                .Single(range => range.GetProperty("address").GetInt32() == cpu.PC - 1);
            Require(cpu.Status == AvmStatus.Halted && cpu.ReadMemory(addresses["r"]) == (guard == 0 ? 4 : 9) &&
                cpu.ReadMemory(addresses["r"] + 1) == 0 && stop.GetProperty("owner").ValueEquals(guard == 0 ? "halt" : "return"),
                "Independent image or external exit map disagrees with branch oracle.");
        }
        string input = Path.Combine(first, "result.act");
        string config = Path.Combine(first, "processor.json");
        string output = Path.Combine(first, "output");
        File.WriteAllText(input, "main { var x: int16; if true { x = 1 }; x++ }");
        Require(Compile(first, 1).Contains("ACT-UNASSIGNED"), "Branch DA failure missing.");
        ReadStatus(output, "failed");
        File.WriteAllText(input, source);
        int reserve = 256 - image.RequiredSpan;
        File.WriteAllText(config, $$"""{"ramBytes":256,"reservedTopBytes":{{reserve}},"stackBudgetBytes":0}""");
        Compare(Path.Combine(SuccessfulBuild(first), "program.avmi"), reassembled);
        File.WriteAllText(config, $$"""{"ramBytes":256,"reservedTopBytes":{{reserve + 1}},"stackBudgetBytes":0}""");
        Require(Compile(first, 1).Contains("ACT-TARGET-FIT"), "One-byte-overflow branch image published.");
        ReadStatus(output, "failed");
        File.WriteAllText(config, targetJson);
        Require(SuccessfulBuild(first) == snapshot, "Branch publication retry did not recover its identity.");
        Console.WriteLine($"PASS control-flow publication: two directories, five files, independent AVMI reassembly, identity, exact fit {image.RequiredSpan}, failed-build recovery.");
    }

    private static void CheckNumericPublication(string first, string second, string reassembled)
    {
        foreach (string input in new[] { first, second })
            File.WriteAllText(Path.Combine(input, "result.act"), Program.StorageSource);
        string numeric = SuccessfulBuild(first);
        string repeated = SuccessfulBuild(second);
        foreach (string file in Files) Compare(Path.Combine(numeric, file), Path.Combine(repeated, file));
        RunTool(numeric, "ActAsmCli", 0, "assemble", Path.Combine(numeric, "program.asm"), "-o", reassembled, "--image");
        Compare(Path.Combine(numeric, "program.avmi"), reassembled);
        byte[] imageBytes = File.ReadAllBytes(reassembled);
        var image = ProgramImageFile.Decode(imageBytes);
        var target = ProcessorTarget.Parse(File.ReadAllText(Path.Combine(first, "processor.json")));
        string manifest = File.ReadAllText(Path.Combine(numeric, "build.json"));
        string map = File.ReadAllText(Path.Combine(numeric, "symbols.map.json"));
        Require(Artifacts.Verify(manifest, "result.act", Program.StorageSource, target, imageBytes, map),
            "Published numeric artifacts have mismatched identities.");

        string source = Path.Combine(first, "result.act");
        File.WriteAllText(source, "/// moved spans\n" + Program.StorageSource);
        string shifted = SuccessfulBuild(first);
        Compare(Path.Combine(shifted, "program.avmi"), reassembled);
        string wrongMap = File.ReadAllText(Path.Combine(shifted, "symbols.map.json"));
        Require(!Artifacts.Verify(manifest, "result.act", Program.StorageSource, target, imageBytes, wrongMap),
            "Numeric build accepted a map from another source with identical AVMI.");
        File.WriteAllText(source, "var x: uint8 = 255\nmain { x = x + 1 }");
        Require(Compile(first, 1).Contains("ACT-TYPE"), "Expected Slice A narrowing diagnostic in CLI.");
        ReadStatus(Path.Combine(first, "output"), "failed");
        File.WriteAllText(source, Program.StorageSource);
        Require(SuccessfulBuild(first) == numeric, "Numeric retry failed to select the original build.");

        using var mapped = JsonDocument.Parse(map);
        var result = mapped.RootElement.GetProperty("globals").EnumerateArray().Single(s =>
            s.GetProperty("name").ValueEquals("result"));
        int address = result.GetProperty("address").GetInt32();
        var cpu = new AvmCpu(target.RamBytes);
        Require(cpu.LoadImage(image.Memory.Span, image.Entry) && cpu.Run(), "Numeric CLI reassembly failed to load.");
        cpu.Execute(4096, 4096);
        Require(cpu.Status == AvmStatus.Halted && cpu.ReadMemory(address) == 0x81 &&
            cpu.ReadMemory(address + 1) == 0xff, "Independently assembled CLI image did not yield int16 -127.");
        Console.WriteLine("PASS numeric CLI cross-checkout artifacts, reassembled execution, map identity, failed narrowing build and recovery.");
    }

    private static void CheckOperatorPublication(string first, string second, string reassembled)
    {
        string fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        using var catalog = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(fixtures, "numeric-reference-cases.json")));
        string source = catalog.RootElement.GetProperty("cases").EnumerateArray().Single(c =>
            c.GetProperty("id").ValueEquals("N72-20")).GetProperty("source").GetString()!;
        foreach (string directory in new[] { first, second }) File.WriteAllText(Path.Combine(directory, "result.act"), source);
        string build = SuccessfulBuild(first);
        string other = SuccessfulBuild(second);
        foreach (string file in Files) Compare(Path.Combine(build, file), Path.Combine(other, file));
        RunTool(build, "ActAsmCli", 0, "assemble", Path.Combine(build, "program.asm"), "-o", reassembled, "--image");
        Compare(reassembled, Path.Combine(build, "program.avmi"));
        byte[] bytes = File.ReadAllBytes(reassembled);
        Require(Convert.ToHexStringLower(SHA256.HashData(bytes)) ==
            "adef834307e0972f29f874924e709441220c36f97bf66ce1f2bc6f88fcf5a034", "Accepted N72-20 AVMI changed.");
        string map = File.ReadAllText(Path.Combine(build, "symbols.map.json"));
        string manifest = File.ReadAllText(Path.Combine(build, "build.json"));
        var target = ProcessorTarget.Parse(File.ReadAllText(Path.Combine(first, "processor.json")));
        Require(Artifacts.Verify(manifest, "result.act", source, target, bytes, map), "CLI branching map identity failed.");
        var image = ProgramImageFile.Decode(bytes);
        var cpu = new AvmCpu(target.RamBytes);
        Require(cpu.LoadImage(image.Memory.Span, image.Entry) && cpu.Run(), "CLI branching image failed to load.");
        cpu.Execute(4096, 4096);
        using var data = JsonDocument.Parse(map);
        var root = data.RootElement;
        var r = root.GetProperty("globals").EnumerateArray().Single(g => g.GetProperty("name").ValueEquals("r"));
        var ranges = root.GetProperty("ranges").EnumerateArray().Where(o => o.GetProperty("kind").ValueEquals("instruction"))
            .Select(o => o.GetProperty("address").GetInt32()).ToHashSet();
        var labels = root.GetProperty("controlTargets").EnumerateArray().ToArray();
        Require(root.GetProperty("schema").GetInt32() == 2 && labels.Length > 0 &&
            labels.All(l => ranges.Contains(l.GetProperty("address").GetInt32())) &&
            labels.Any(l => l.GetProperty("resultType").ValueEquals("bool")) &&
            cpu.Status == AvmStatus.Halted && cpu.ReadMemory(r.GetProperty("address").GetInt32()) == 0,
            "CLI reassembly or published branch join differs from the fixture.");
        string input = Path.Combine(first, "result.act");
        File.WriteAllText(input, "\n" + source);
        string shifted = SuccessfulBuild(first);
        Compare(Path.Combine(shifted, "program.avmi"), reassembled);
        Require(!Artifacts.Verify(manifest, "result.act", source, target, bytes,
            File.ReadAllText(Path.Combine(shifted, "symbols.map.json"))), "Stale join source map selected.");
        File.WriteAllText(input, "const k = 1 mod 0\nmain {}");
        Require(Compile(first, 1).Contains("ACT-CONST-DIVZERO"), "Expected compile-time zero divisor.");
        ReadStatus(Path.Combine(first, "output"), "failed");
        File.WriteAllText(input, source);
        Require(SuccessfulBuild(first) == build, "Branching build retry selected a different snapshot.");
        Console.WriteLine("PASS published short-circuit AVMI and typed joins, cross-directory identity, independent CLI reassembly, failed publication and recovery.");
    }

    private static void CheckWidePublication(string first, string second, string reassembled, string source, byte[] expected)
    {
        const string targetJson = """{"ramBytes":4096,"reservedTopBytes":2,"stackBudgetBytes":0}""";
        foreach (string directory in new[] { first, second })
        {
            File.WriteAllText(Path.Combine(directory, "result.act"), source);
            File.WriteAllText(Path.Combine(directory, "processor.json"), targetJson);
        }
        string build = SuccessfulBuild(first);
        string repeat = SuccessfulBuild(second);
        foreach (string file in Files) Compare(Path.Combine(build, file), Path.Combine(repeat, file));
        RunTool(build, "ActAsmCli", 0, "assemble", Path.Combine(build, "program.asm"), "-o", reassembled, "--image");
        Compare(reassembled, Path.Combine(build, "program.avmi"));
        byte[] avmi = File.ReadAllBytes(reassembled);
        var target = ProcessorTarget.Parse(targetJson);
        string manifest = File.ReadAllText(Path.Combine(build, "build.json"));
        string map = File.ReadAllText(Path.Combine(build, "symbols.map.json"));
        Require(Artifacts.Verify(manifest, "result.act", source, target, avmi, map) &&
            !Artifacts.Verify(manifest, "result.act", source, target with { RamBytes = 256 }, avmi, map) &&
            !Artifacts.Verify(manifest, "result.act", source + "\n", target, avmi, map),
            "Wide CLI source/target provenance mismatch.");
        var image = ProgramImageFile.Decode(avmi);
        var cpu = new AvmCpu(target.RamBytes);
        Require(cpu.LoadImage(image.Memory.Span, image.Entry) && cpu.PC == image.Entry && cpu.Run(),
            "Wide CLI reassembly entry failed to load.");
        cpu.Execute(32768, 32768);
        using var mapped = JsonDocument.Parse(map);
        var x = mapped.RootElement.GetProperty("globals").EnumerateArray().Single(s => s.GetProperty("name").ValueEquals("x"));
        int address = x.GetProperty("address").GetInt32();
        Require(cpu.Status == AvmStatus.Halted && x.GetProperty("width").GetInt32() == 8 &&
            x.GetProperty("type").ValueEquals("uint64") && address == 2 && cpu.ReadMemory(0) == 165 &&
            Enumerable.Range(address, 8).Select(cpu.ReadMemory).SequenceEqual(expected),
            "Wide typed symbol map or independently reassembled live RAM differs.");
        string input = Path.Combine(first, "result.act");
        string config = Path.Combine(first, "processor.json");
        string output = Path.Combine(first, "output");
        File.WriteAllText(input, "\n" + source);
        string shifted = SuccessfulBuild(first);
        Compare(reassembled, Path.Combine(shifted, "program.avmi"));
        Require(!Artifacts.Verify(manifest, "result.act", source, target, avmi,
            File.ReadAllText(Path.Combine(shifted, "symbols.map.json"))), "Stale wide source map selected.");
        avmi[^1] ^= 1;
        Require(!Artifacts.Verify(manifest, "result.act", source, target, avmi, map), "Damaged wide AVMI accepted.");
        File.WriteAllText(input, "const x: uint64 = 18446744073709551615\nconst p = x * x\nmain {}");
        Require(Compile(first, 1).Contains("ACT-CONST-RANGE"), "Missing required wide product overflow diagnostic.");
        ReadStatus(output, "failed");
        File.WriteAllText(input, source);
        File.WriteAllText(config, """{"ramBytes":4096,"reservedTopBytes":4094,"stackBudgetBytes":0}""");
        Require(Compile(first, 1).Contains("ACT-TARGET-FIT"), "Over-capacity wide build published.");
        ReadStatus(output, "failed");
        File.WriteAllText(config, targetJson);
        Require(SuccessfulBuild(first) == build, "Recovered wide snapshot differs.");
        Console.WriteLine("PASS wide CLI determinism, provenance, independent reassembly, typed live RAM and failed-build recovery.");
    }

    private static void CheckPublishedKernelFault(string input, string source)
    {
        string snapshot = ReadStatus(Path.Combine(input, "output"), "success")!;
        var image = ProgramImageFile.Decode(File.ReadAllBytes(Path.Combine(snapshot, "program.avmi")));
        using var mapped = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(snapshot, "symbols.map.json")));
        var root = mapped.RootElement;
        var slots = root.GetProperty("globals").EnumerateArray().ToDictionary(s => s.GetProperty("name").GetString()!);
        var cpu = new AvmCpu(4096);
        Require(cpu.LoadImage(image.Memory.Span, image.Entry), "Published kernel image could not load.");
        int divisor = slots["n"].GetProperty("address").GetInt32();
        for (int i = 0; i < 8; i++) Require(cpu.TryWriteMemory(divisor + i, 0), "Cannot set paused divisor.");
        Require(cpu.Run(), "Published kernel image could not start.");
        cpu.Execute(32768, 32768);
        Require(cpu.Status == AvmStatus.Faulted && cpu.Fault?.Code == AvmFaultCode.DivisionByZero,
            "Published zero-divisor input missed its processor fault.");
        var at = root.GetProperty("ranges").EnumerateArray().Single(r => r.GetProperty("address").GetInt32() == cpu.PC)
            .GetProperty("source");
        int x = slots["x"].GetProperty("address").GetInt32();
        byte[] product = [3, 0, 0, 0, 4, 0, 0, 0];
        Require(source.Substring(at.GetProperty("start").GetInt32(), at.GetProperty("length").GetInt32()) == "/=" &&
            cpu.Decode(cpu.PC).Definition?.Name is "DIV" or "SDIV" &&
            product.SequenceEqual(Enumerable.Range(x, 8).Select(cpu.ReadMemory)) && cpu.ReadMemory(0) == 165,
            "Published kernel fault attribution, previous product, or byte canary differs.");
        Console.WriteLine("PASS published native fault PC maps to wide /= and preserves the previous 64-bit product.");
    }

    private static void CheckPublishedRam(string input, string build)
    {
        string source = File.ReadAllText(Path.Combine(input, "result.act"));
        var target = ProcessorTarget.Parse(File.ReadAllText(Path.Combine(input, "processor.json")));
        string manifest = File.ReadAllText(Path.Combine(build, "build.json"));
        string map = File.ReadAllText(Path.Combine(build, "symbols.map.json"));
        byte[] bytes = File.ReadAllBytes(Path.Combine(build, "program.avmi"));
        Require(Artifacts.Verify(manifest, "result.act", source, target, bytes, map), "Published artifact identities differ.");
        using var document = JsonDocument.Parse(map);
        var symbol = document.RootElement.GetProperty("globals").EnumerateArray().Single(g => g.GetProperty("name").ValueEquals("result"));
        int address = symbol.GetProperty("address").GetInt32();
        var image = ProgramImageFile.Decode(bytes);
        var cpu = new AvmCpu(target.RamBytes);
        Require(symbol.GetProperty("width").GetInt32() == 2 && symbol.GetProperty("type").ValueEquals("int16") &&
            address >= 0 && address + 2 <= image.Entry && image.Entry == document.RootElement.GetProperty("entry").GetInt32() &&
            cpu.LoadImage(image.Memory.Span, image.Entry) && cpu.PC == image.Entry && cpu.Run(), "Published map or entry could not be used.");
        cpu.Execute(4096, 4096);
        Require(cpu.Status == AvmStatus.Halted && cpu.ReadMemory(address) == 0x1e && cpu.ReadMemory(address + 1) == 0,
            "Published program did not produce 30 at the verified map address.");
    }

    private static string CopyInputs(string scratch, string name)
    {
        string directory = Directory.CreateDirectory(Path.Combine(scratch, name)).FullName;
        foreach (string file in new[] { "result.act", "processor.json" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, "fixtures", file), Path.Combine(directory, file));
        return directory;
    }

    private static string SuccessfulBuild(string directory)
    {
        Compile(directory, 0);
        string build = ReadStatus(Path.Combine(directory, "output"), "success")!;
        Require(Directory.GetFiles(build).Length == Files.Length, "Unexpected number of published files.");
        string hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(build, "build.json"))));
        Require(hash == Path.GetFileName(build), "Snapshot ID differs from the published manifest hash.");
        return build;
    }

    private static string Compile(string directory, int exitCode) =>
        RunTool(directory, "ActScriptCli", exitCode, "build", Path.Combine(directory, "result.act"),
            "--target", Path.Combine(directory, "processor.json"), "-o", Path.Combine(directory, "output"));

    private static string? ReadStatus(string output, string expectedState)
    {
        using var status = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(output, "actscript.current.json")));
        var root = status.RootElement;
        Require(root.GetProperty("format").ValueEquals("actscript-output-1") &&
            root.GetProperty("state").ValueEquals(expectedState), $"Expected {expectedState} CLI output status.");
        var path = root.GetProperty("build");
        if (expectedState == "failed")
        {
            Require(path.ValueKind == JsonValueKind.Null, "A failed attempt points at a build.");
            return null;
        }
        string relative = path.GetString()!;
        string id = Path.GetFileName(relative);
        Require(relative == "builds/" + id && id.Length == 64 && id.All(char.IsAsciiHexDigit),
            "The build pointer must select a content-addressed snapshot.");
        return Path.Combine(output, "builds", id);
    }

    private static string RunTool(string workingDirectory, string assembly, int exitCode, params string[] arguments)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, assembly + ".dll"));
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {assembly}.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new InvalidOperationException($"{assembly} exceeded the CLI fixture timeout.");
        }
        string output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
        Require(process.ExitCode == exitCode, $"{assembly} exited {process.ExitCode}, expected {exitCode}. {output}");
        return output;
    }

    private static void Compare(string actual, string expected) =>
        Require(File.ReadAllBytes(actual).AsSpan().SequenceEqual(File.ReadAllBytes(expected)), $"Content differs in {actual}.");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
