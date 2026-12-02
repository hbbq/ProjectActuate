using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScript;

/// <summary>Portable source attribution for a single-file build. Select the manifest
/// from the intended build before resolving any source name to a RAM address.</summary>
public static class Artifacts
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        WriteIndented = true,
        NewLine = "\n"
    };

    private sealed record Tool(string Name, string Version, string ModuleId);
    private sealed record ManifestData(int Schema, string Source, string SourceSha256, ProcessorTarget Target,
        string TargetSha256, string ImageSha256, string MapSha256, string AssemblySha256, string ReportSha256,
        Tool Compiler, Tool Assembler, Tool Processor, int AvmiVersion, string[] Libraries, string[] HostServices);

    internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json) + "\n";
    internal static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string LogicalName(string path) => Path.GetFileName(path.Replace('\\', '/'));

    private static Tool Identify(Assembly assembly) =>
        new(assembly.GetName().Name!, assembly.GetName().Version!.ToString(), assembly.ManifestModule.ModuleVersionId.ToString());

    internal static string Manifest(string name, string source, ProcessorTarget target, byte[] avmi,
        string map, string assembly, string report) => Serialize(new ManifestData(
            1, name, Hash(source), target, Hash(Serialize(target)), Hash(avmi), Hash(map), Hash(assembly), Hash(report),
            Identify(typeof(Compiler).Assembly), Identify(typeof(Assembler).Assembly), Identify(typeof(AvmCpu).Assembly),
            1, [], []));

    public static bool Verify(string manifestJson, string sourceName, string source, ProcessorTarget target,
        byte[] avmi, string mapJson)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<ManifestData>(manifestJson, Json);
            return manifest is { Schema: 1, AvmiVersion: 1 } && manifest.Source == LogicalName(sourceName)
                && target.Validate() is null && manifest.Target == target && manifest.TargetSha256 == Hash(Serialize(target))
                && manifest.SourceSha256 == Hash(source) && manifest.ImageSha256 == Hash(avmi)
                && manifest.MapSha256 == Hash(mapJson);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
