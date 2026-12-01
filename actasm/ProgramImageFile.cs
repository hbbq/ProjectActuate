using System;
using System.Buffers.Binary;
using System.IO;
using ProjectActuate.Avm;

namespace ProjectActuate.ActAsm;

/// <summary>The AVMI v1 envelope for zero-based executable bytes. Debug information is external.</summary>
public static class ProgramImageFile
{
    public const int HeaderSize = 14;
    private const byte FormatVersion = 1;

    public static byte[] Encode(ProgramImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        byte[] file = new byte[HeaderSize + image.RequiredSpan];
        "AVMI"u8.CopyTo(file);
        file[4] = FormatVersion;
        file[5] = (byte)image.IsaMajor;
        file[6] = (byte)image.IsaMinor;
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), image.Entry);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(10), (uint)image.RequiredSpan);
        image.Memory.Span.CopyTo(file.AsSpan(HeaderSize));
        return file;
    }

    public static ProgramImage Decode(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSize || !file[..4].SequenceEqual("AVMI"u8))
        {
            throw new InvalidDataException("Missing AVMI image header.");
        }
        if (file[4] != FormatVersion || file[7] != 0)
        {
            throw new InvalidDataException("Unsupported AVMI image format.");
        }
        if (file[5] != AvmInstructionSet.MajorVersion || file[6] != AvmInstructionSet.MinorVersion)
        {
            throw new InvalidDataException($"Unsupported image ISA {file[5]}.{file[6]}.");
        }

        ushort entry = BinaryPrimitives.ReadUInt16LittleEndian(file[8..]);
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(file[10..]);
        if (length is 0 or > AvmCpu.AddressSpaceSize || length != file.Length - HeaderSize || entry >= length)
        {
            throw new InvalidDataException("Invalid image size or entry address.");
        }
        return new ProgramImage(entry, file[HeaderSize..]);
    }
}
