using System;
using System.Collections.Generic;
using ProjectActuate.Avm;

namespace ProjectActuate.ActAsm;

public sealed record DisassemblyLine(int Address, string Text, ReadOnlyMemory<byte> Bytes, bool Valid,
    string? Diagnostic = null)
{
    public string Hex => Convert.ToHexStringLower(Bytes.Span);
}

/// <summary>Linear inspection of supplied bytes. Code and data use the same address space.</summary>
public static class Disassembler
{
    public static DisassemblyLine Decode(ReadOnlySpan<byte> memory, int address)
    {
        if ((uint)address >= Math.Min(memory.Length, AvmCpu.AddressSpaceSize))
        {
            return new(address, "", ReadOnlyMemory<byte>.Empty, false, "Address is outside the supplied bytes.");
        }

        var decoded = AvmInstructionSet.Decode(memory, address);
        if (!decoded.Valid)
        {
            byte value = memory[address];
            return new(address, $".byte 0x{value:X2}", new byte[] { value }, false, decoded.Text);
        }

        return new(address, decoded.Text, memory.Slice(address, decoded.Length).ToArray(), true);
    }

    /// <summary>Decode exactly the selected bytes. An instruction crossing the end is truncated.</summary>
    public static IReadOnlyList<DisassemblyLine> DecodeRange(ReadOnlySpan<byte> memory, int start, int count)
    {
        int limit = Math.Min(memory.Length, AvmCpu.AddressSpaceSize);
        if ((uint)start > limit)
        {
            throw new ArgumentOutOfRangeException(nameof(start));
        }
        if ((uint)count > limit - start)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        int end = start + count;
        var lines = new List<DisassemblyLine>();
        for (int address = start; address < end;)
        {
            DisassemblyLine line = Decode(memory[..end], address);
            lines.Add(line);
            address += line.Bytes.Length;
        }
        return lines.AsReadOnly();
    }
}
