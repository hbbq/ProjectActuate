using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ProjectActuate.ActScript;

if (args is not ["build", var sourceFile, "--target", var targetFile, "-o", var output])
{
    Console.Error.WriteLine("Usage: actscript build <source.act> --target <processor.json> -o <build directory>");
    return 2;
}

try
{
    return Build(sourceFile, targetFile, output);
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static int Build(string sourceFile, string targetFile, string output)
{
    string root = Path.GetFullPath(output);
    string status = Path.Combine(root, "actscript.current.json");
    string lockPath = Path.Combine(root, ".actscript.lock");
    string snapshots = Path.Combine(root, "builds");
    var comparer = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    foreach (string input in new[] { Path.GetFullPath(sourceFile), Path.GetFullPath(targetFile) })
    {
        if (input.Equals(status, comparer) || input.Equals(lockPath, comparer) ||
            input.Equals(snapshots, comparer) || input.StartsWith(snapshots + Path.DirectorySeparatorChar, comparer))
            throw new ArgumentException("Source and target must be separate from the compiler's output artifacts.");
    }

    Directory.CreateDirectory(root);
    // Keep this lock file between invocations. Closing the handle releases the lock,
    // including after a crash. A competing writer cannot publish another status.
    using var writer = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    if (File.Exists(status))
    {
        using var prior = JsonDocument.Parse(File.ReadAllText(status));
        if (prior.RootElement.ValueKind != JsonValueKind.Object ||
            !prior.RootElement.TryGetProperty("format", out var format) ||
            format.ValueKind != JsonValueKind.String || !format.ValueEquals("actscript-output-1"))
            throw new IOException("The status filename is occupied by a different file.");
    }

    WriteStatus(status, "building");
    try
    {
        var source = ReadUtf8(sourceFile);
        var target = ProcessorTarget.Parse(ReadUtf8(targetFile));
        var result = Compiler.Build(sourceFile, source, target);
        if (result.Artifact is not { } artifact)
        {
            foreach (var diagnostic in result.Diagnostics)
            {
                Console.Error.WriteLine($"{sourceFile}({diagnostic.Span.Line},{diagnostic.Span.Column}): error {diagnostic.Code}: {diagnostic.Message}");
                if (diagnostic.Related is { } location)
                    Console.Error.WriteLine($"  Related declaration at ({location.Line},{location.Column}).");
            }
            WriteStatus(status, "failed");
            return 1;
        }

        string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(artifact.ManifestJson)));
        Directory.CreateDirectory(snapshots);
        string destination = Path.Combine(snapshots, id);
        Publish(destination, artifact);
        WriteStatus(status, "success", $"builds/{id}");
        Console.WriteLine(Path.Combine(destination, "program.avmi"));
        return 0;
    }
    catch
    {
        WriteStatus(status, "failed");
        throw;
    }
}

static string ReadUtf8(string path)
{
    var bytes = File.ReadAllBytes(path);
    int start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
    return new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
}

static void WriteStatus(string path, string state, string? build = null)
{
    string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        File.WriteAllText(temp, JsonSerializer.Serialize(new { format = "actscript-output-1", state, build }) + "\n");
        File.Move(temp, path, overwrite: true);
    }
    finally
    {
        File.Delete(temp);
    }
}

static void Publish(string destination, CompiledProgram artifact)
{
    var files = new Dictionary<string, byte[]>
    {
        ["program.avmi"] = artifact.Avmi,
        ["program.asm"] = Encoding.UTF8.GetBytes(artifact.Assembly),
        ["symbols.map.json"] = Encoding.UTF8.GetBytes(artifact.MapJson),
        ["build.json"] = Encoding.UTF8.GetBytes(artifact.ManifestJson),
        ["report.json"] = Encoding.UTF8.GetBytes(artifact.ReportJson)
    };
    if (Directory.Exists(destination))
    {
        foreach (var (name, bytes) in files)
            if (!File.ReadAllBytes(Path.Combine(destination, name)).AsSpan().SequenceEqual(bytes))
                throw new IOException($"Stored build differs from current artifacts at {name}.");
        return;
    }

    string staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
    Directory.CreateDirectory(staging);
    try
    {
        foreach (var (name, bytes) in files)
            File.WriteAllBytes(Path.Combine(staging, name), bytes);
        Directory.Move(staging, destination);
    }
    finally
    {
        if (Directory.Exists(staging))
        {
            foreach (string name in files.Keys)
                File.Delete(Path.Combine(staging, name));
            Directory.Delete(staging);
        }
    }
}
