using System;
using System.Collections.Generic;
using System.Linq;
using ProjectActuate.Avm;

namespace ProjectActuate.ActAsm;

public sealed class ProgramImage
{
    private readonly byte[] _memory;

    public ProgramImage(ushort entry, ReadOnlySpan<byte> memory, DebugMap? debug = null)
    {
        if (memory.IsEmpty || memory.Length > AvmCpu.AddressSpaceSize)
        {
            throw new ArgumentOutOfRangeException(nameof(memory), "A program image requires 1–65,536 bytes.");
        }

        if (entry >= memory.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(entry), "The entry address must be inside the initial memory image.");
        }

        Entry = entry;
        _memory = memory.ToArray();
        Debug = debug;
    }

    public ushort Entry { get; }
    public ReadOnlyMemory<byte> Memory => _memory;
    public int RequiredSpan => _memory.Length;
    public int IsaMajor => AvmInstructionSet.MajorVersion;
    public int IsaMinor => AvmInstructionSet.MinorVersion;
    public DebugMap? Debug { get; }
}

public sealed record AssemblyResult(ProgramImage? Image, IReadOnlyList<AssemblyDiagnostic> Diagnostics);

public sealed record AssemblyDiagnostic(string File, int Line, int Column, string Message)
{
    public override string ToString() => FormattableString.Invariant($"{File}({Line},{Column}): error: {Message}");
}

public sealed record SourceFile(string Path, string Text, string? IncludedFrom, int IncludeLine);

public sealed record ResolvedSymbol(string Name, long Value, bool IsLabel, string File, int Line, int Column);

public sealed record ListingEntry(
    string File, int Line, int Column, string Text, int Address, int Length, bool IsInstruction,
    ReadOnlyMemory<byte> OriginalBytes);

public sealed class DebugMap
{
    private readonly ListingEntry[] _byAddress;

    internal DebugMap(IEnumerable<SourceFile> files, IEnumerable<ResolvedSymbol> symbols, IEnumerable<ListingEntry> entries)
    {
        Files = Array.AsReadOnly(files.ToArray());
        Symbols = Array.AsReadOnly(symbols.ToArray());
        Entries = Array.AsReadOnly(entries.ToArray());
        _byAddress = Entries.OrderBy(entry => entry.Address).ToArray();
    }

    public IReadOnlyList<SourceFile> Files { get; }
    public IReadOnlyList<ResolvedSymbol> Symbols { get; }
    public IReadOnlyList<ListingEntry> Entries { get; }

    /// <summary>Find the source entry covering any byte at the address, including instruction operands and data.</summary>
    public ListingEntry? FindAt(int address)
    {
        int start = 0;
        int end = _byAddress.Length;
        while (start < end)
        {
            int middle = (start + end) / 2;
            var candidate = _byAddress[middle];
            if (address < candidate.Address)
            {
                end = middle;
            }
            else if (address >= candidate.Address + candidate.Length)
            {
                start = middle + 1;
            }
            else
            {
                return candidate;
            }
        }

        return null;
    }
}
