using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;

namespace ProjectActuate.ActAsmCli;

internal static class Program
{
    private const string Usage = """
        ActASM for AVM-16 ISA 1.1
        assemble <source.asm> -o <output> [--raw | --image]
            [--listing <file>] [--symbols <file>] [--map <file>] [--hex <file>]
        disassemble <input> [--raw | --image] [--start <address>] [--length <bytes>] [--source]
        A .avm extension selects AVMI. Other extensions select raw bytes unless overridden.
        """;

    public static int Main(string[] args)
    {
        if (args is ["--help"] or ["-h"] or ["help"])
        {
            Console.WriteLine(Usage);
            return 0;
        }

        try
        {
            if (args.Length < 2)
            {
                throw new UsageException("Specify a command and an input file.");
            }

            return args[0] switch
            {
                "assemble" => Assemble(args[1], args.AsSpan(2)),
                "disassemble" => Disassemble(args[1], args.AsSpan(2)),
                _ => throw new UsageException($"Unknown command '{args[0]}'."),
            };
        }
        catch (UsageException error)
        {
            Console.Error.WriteLine(error.Message);
            Console.Error.WriteLine(Usage);
            return 2;
        }
        catch (InvalidDataException error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine(error.Message);
            return 3;
        }
    }

    private static int Assemble(string sourcePath, ReadOnlySpan<string> args)
    {
        var options = ReadOptions(args, ["--output", "--listing", "--symbols", "--map", "--hex"], ["--raw", "--image"]);
        if (options["--output"] is not string outputPath)
        {
            throw new UsageException("Assemble requires -o or --output.");
        }
        bool imageFormat = IsImage(outputPath, options);
        var outputs = options.Values.Where(value => value is not null).Select(path => Path.GetFullPath(path!)).ToArray();
        var paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        if (outputs.Distinct(paths).Count() != outputs.Length ||
            outputs.Contains(Path.GetFullPath(sourcePath), paths))
        {
            throw new UsageException("Output files must have distinct paths and must differ from the source.");
        }

        bool debug = options["--listing"] is not null || options["--symbols"] is not null || options["--map"] is not null;
        var includes = new HashSet<string>(paths);
        var result = Assembler.Assemble(sourcePath, File.ReadAllText(sourcePath), path =>
        {
            includes.Add(path);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }, debug);

        foreach (var diagnostic in result.Diagnostics)
        {
            Console.Error.WriteLine(FormattableString.Invariant(
                $"{diagnostic.File}:{diagnostic.Line}:{diagnostic.Column}: {diagnostic.Message}"));
        }
        if (result.Image is not { } image)
        {
            return 1;
        }
        if (outputs.Any(includes.Contains))
        {
            throw new UsageException("Output files must differ from included sources.");
        }

        File.WriteAllBytes(outputPath, imageFormat ? ProgramImageFile.Encode(image) : image.Memory.ToArray());
        if (options["--listing"] is string listing)
        {
            File.WriteAllText(listing, FormatListing(image.Debug!));
        }
        if (options["--symbols"] is string symbols)
        {
            File.WriteAllLines(symbols, image.Debug!.Symbols.Select(item => FormattableString.Invariant(
                $"{item.Name} = {item.Value} ({(item.IsLabel ? "label" : "constant")}) {item.File}:{item.Line}:{item.Column}")));
        }
        if (options["--map"] is string map)
        {
            File.WriteAllText(map, JsonSerializer.Serialize(new
            {
                SchemaVersion = 1,
                image.IsaMajor,
                image.IsaMinor,
                image.Entry,
                image.RequiredSpan,
                Debug = image.Debug,
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        if (options["--hex"] is string hex)
        {
            File.WriteAllLines(hex, Enumerable.Range(0, (image.RequiredSpan + 15) / 16).Select(index =>
            {
                int offset = index * 16;
                return FormatHex(image.Memory.Span.Slice(offset, Math.Min(16, image.RequiredSpan - offset)));
            }));
        }
        Console.Error.WriteLine(FormattableString.Invariant(
            $"Assembled {image.RequiredSpan} bytes. Entry 0x{image.Entry:X4}."));
        if (!imageFormat && image.Entry != 0)
        {
            Console.Error.WriteLine("Raw output has no entry field. Use the reported entry when loading.");
        }
        return 0;
    }

    private static int Disassemble(string path, ReadOnlySpan<string> args)
    {
        var options = ReadOptions(args, ["--start", "--length"], ["--raw", "--image", "--source"]);
        bool imageFormat = IsImage(path, options);
        using var stream = File.OpenRead(path);
        long max = AvmCpu.AddressSpaceSize + (imageFormat ? ProgramImageFile.HeaderSize : 0);
        if (stream.Length is 0 || stream.Length > max)
        {
            throw new InvalidDataException("Input size is outside the supported address span.");
        }
        byte[] file = new byte[(int)stream.Length];
        stream.ReadExactly(file);

        ProgramImage? image = imageFormat ? ProgramImageFile.Decode(file) : null;
        ReadOnlySpan<byte> memory = image is null ? file : image.Memory.Span;
        int start = ReadNumber(options["--start"], 0);
        int count = ReadNumber(options["--length"], memory.Length - start);
        if (start >= memory.Length || count <= 0 || count > memory.Length - start)
        {
            throw new UsageException("The selected disassembly range must be nonempty and fit the input bytes.");
        }

        bool source = options.ContainsKey("--source");
        int entry = image?.Entry ?? 0;
        if (source)
        {
            if (start != 0)
            {
                Console.WriteLine($".org 0x{start:X4}");
            }
            Console.WriteLine($".entry 0x{(entry >= start && entry < start + count ? entry : start):X4}");
        }
        else if (image is not null)
        {
            Console.WriteLine($"AVMI v1 · ISA {image.IsaMajor}.{image.IsaMinor} · entry 0x{entry:X4} · {memory.Length} bytes");
        }

        foreach (DisassemblyLine line in Disassembler.DecodeRange(memory, start, count))
        {
            string note = line.Diagnostic is null ? "" : $" ; {line.Diagnostic}";
            Console.WriteLine(source ? $"{line.Text}{note}"
                : $"{line.Address:X4}  {FormatHex(line.Bytes.Span),-11}  {line.Text}{note}");
        }
        return 0;
    }

    private static Dictionary<string, string?> ReadOptions(ReadOnlySpan<string> args,
        string[] valueOptions, string[] flags)
    {
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i] == "-o" ? "--output" : args[i];
            if (options.ContainsKey(key))
            {
                throw new UsageException($"Option '{key}' was repeated.");
            }
            if (flags.Contains(key))
            {
                options[key] = null;
            }
            else if (valueOptions.Contains(key) && i + 1 < args.Length && !args[i + 1].StartsWith('-'))
            {
                options[key] = args[++i];
            }
            else
            {
                throw new UsageException($"Unknown option or missing value for '{key}'.");
            }
        }
        foreach (string key in valueOptions)
        {
            options.TryAdd(key, null);
        }
        return options;
    }

    private static bool IsImage(string path, Dictionary<string, string?> options)
    {
        bool raw = options.ContainsKey("--raw");
        bool image = options.ContainsKey("--image");
        if (raw && image)
        {
            throw new UsageException("Choose either --raw or --image.");
        }
        return image || !raw && string.Equals(Path.GetExtension(path), ".avm", StringComparison.OrdinalIgnoreCase);
    }

    private static int ReadNumber(string? text, int fallback)
    {
        if (text is null)
        {
            return fallback;
        }
        bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (int.TryParse(hex ? text.AsSpan(2) : text.AsSpan(), hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
            CultureInfo.InvariantCulture, out int value) && value >= 0)
        {
            return value;
        }
        throw new UsageException($"Invalid nonnegative address or size '{text}'.");
    }

    private static string FormatListing(DebugMap debug)
    {
        var listing = new StringBuilder();
        foreach (ListingEntry entry in debug.Entries)
        {
            int preview = Math.Min(12, entry.Length);
            string bytes = FormatHex(entry.OriginalBytes.Span[..preview]);
            if (preview < entry.Length)
            {
                bytes += $" … ({entry.Length} bytes)";
            }
            listing.AppendLine($"{entry.Address:X4}  {bytes,-40}  {entry.File}:{entry.Line}:{entry.Column}  {entry.Text.Trim()}");
        }
        return listing.ToString();
    }

    private static string FormatHex(ReadOnlySpan<byte> bytes) => BitConverter.ToString(bytes.ToArray()).Replace('-', ' ');

    private sealed class UsageException(string message) : Exception(message);
}
