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
        }
        finally
        {
            // Delete only the newly created child of the system temp directory.
            string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            if (scratch.Parent?.FullName == parent && scratch.Name.StartsWith("ProjectActuate-ActScriptChecks-", StringComparison.Ordinal))
                scratch.Delete(recursive: true);
        }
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
