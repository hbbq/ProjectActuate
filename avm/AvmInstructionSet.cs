using System;
using System.Collections.Generic;

namespace ProjectActuate.Avm;

public enum AvmOperandFormat
{
    None, Register, RegisterPair, RegisterTriple, Word, RegisterWord
}

public sealed record AvmInstructionDefinition(
    byte Opcode, string Name, AvmOperandFormat OperandFormat, int Length, int Cycles);

public sealed record AvmDecodedInstruction(
    bool Valid, string Text, int Length, int Cycles, AvmInstructionDefinition? Definition);

internal enum AvmOpcode : byte
{
    Nop = 0x00, Halt = 0x01,
    Mov = 0x10, Movi = 0x11, Ldb = 0x12, Ldw = 0x13, Stb = 0x14, Stw = 0x15,
    Ldba = 0x16, Ldwa = 0x17, Stba = 0x18, Stwa = 0x19, Getsp = 0x1a, Setsp = 0x1b,
    Add = 0x20, Adc = 0x21, Sub = 0x22, Sbc = 0x23, Mul = 0x24, Div = 0x25, Mod = 0x26,
    Inc = 0x27, Dec = 0x28, Neg = 0x29, Sdiv = 0x2a, Smod = 0x2b,
    And = 0x30, Or = 0x31, Xor = 0x32, Shl = 0x33, Shr = 0x34, Sar = 0x35, Not = 0x36,
    Cmp = 0x37, Test = 0x38,
    Jmp = 0x40, Jz = 0x41, Jnz = 0x42, Jc = 0x43, Jnc = 0x44, Jn = 0x45, Jnn = 0x46,
    Jv = 0x47, Jnv = 0x48, Jbe = 0x49, Ja = 0x4a, Jl = 0x4b, Jle = 0x4c, Jg = 0x4d,
    Jge = 0x4e, Jmpr = 0x4f,
    Push = 0x50, Pop = 0x51, Call = 0x52, Ret = 0x53, Callr = 0x54,
    In = 0x70, Out = 0x71, Sys = 0x72,
}

/// <summary>AVM-16 v1.1 encodings shared by decoding, timing, and developer tools.</summary>
public static partial class AvmInstructionSet
{
    public const int MajorVersion = 1;
    public const int MinorVersion = 1;
    private static readonly AvmInstructionDefinition?[] ByOpcode = new AvmInstructionDefinition?[256];

    public static IReadOnlyList<AvmInstructionDefinition> Definitions { get; }

    static AvmInstructionSet()
    {
        const AvmOperandFormat none = AvmOperandFormat.None;
        const AvmOperandFormat reg = AvmOperandFormat.Register;
        const AvmOperandFormat pair = AvmOperandFormat.RegisterPair;
        const AvmOperandFormat triple = AvmOperandFormat.RegisterTriple;
        const AvmOperandFormat word = AvmOperandFormat.Word;
        const AvmOperandFormat regWord = AvmOperandFormat.RegisterWord;

        var definitions = new[]
        {
            Define(AvmOpcode.Nop, none),
            Define(AvmOpcode.Halt, none),
            Define(AvmOpcode.Mov, pair),
            Define(AvmOpcode.Movi, regWord),
            Define(AvmOpcode.Ldb, pair, 2),
            Define(AvmOpcode.Ldw, pair, 2),
            Define(AvmOpcode.Stb, pair, 2),
            Define(AvmOpcode.Stw, pair, 2),
            Define(AvmOpcode.Ldba, regWord, 2),
            Define(AvmOpcode.Ldwa, regWord, 2),
            Define(AvmOpcode.Stba, regWord, 2),
            Define(AvmOpcode.Stwa, regWord, 2),
            Define(AvmOpcode.Getsp, reg),
            Define(AvmOpcode.Setsp, reg),
            Define(AvmOpcode.Add, pair),
            Define(AvmOpcode.Adc, pair),
            Define(AvmOpcode.Sub, pair),
            Define(AvmOpcode.Sbc, pair),
            Define(AvmOpcode.Mul, pair, 3),
            Define(AvmOpcode.Div, pair, 3),
            Define(AvmOpcode.Mod, pair, 3),
            Define(AvmOpcode.Inc, reg),
            Define(AvmOpcode.Dec, reg),
            Define(AvmOpcode.Neg, reg),
            Define(AvmOpcode.Sdiv, pair, 3),
            Define(AvmOpcode.Smod, pair, 3),
            Define(AvmOpcode.And, pair),
            Define(AvmOpcode.Or, pair),
            Define(AvmOpcode.Xor, pair),
            Define(AvmOpcode.Shl, pair),
            Define(AvmOpcode.Shr, pair),
            Define(AvmOpcode.Sar, pair),
            Define(AvmOpcode.Not, reg),
            Define(AvmOpcode.Cmp, pair),
            Define(AvmOpcode.Test, pair),
            Define(AvmOpcode.Jmp, word),
            Define(AvmOpcode.Jz, word),
            Define(AvmOpcode.Jnz, word),
            Define(AvmOpcode.Jc, word),
            Define(AvmOpcode.Jnc, word),
            Define(AvmOpcode.Jn, word),
            Define(AvmOpcode.Jnn, word),
            Define(AvmOpcode.Jv, word),
            Define(AvmOpcode.Jnv, word),
            Define(AvmOpcode.Jbe, word),
            Define(AvmOpcode.Ja, word),
            Define(AvmOpcode.Jl, word),
            Define(AvmOpcode.Jle, word),
            Define(AvmOpcode.Jg, word),
            Define(AvmOpcode.Jge, word),
            Define(AvmOpcode.Jmpr, reg),
            Define(AvmOpcode.Push, reg, 2),
            Define(AvmOpcode.Pop, reg, 2),
            Define(AvmOpcode.Call, word, 2),
            Define(AvmOpcode.Ret, none, 2),
            Define(AvmOpcode.Callr, reg, 2),
            Define(AvmOpcode.In, triple, 2),
            Define(AvmOpcode.Out, triple, 2),
            Define(AvmOpcode.Sys, word, 2),
        };
        foreach (AvmInstructionDefinition definition in definitions)
        {
            ByOpcode[definition.Opcode] = definition;
        }
        Definitions = Array.AsReadOnly(definitions);
    }

    public static AvmInstructionDefinition? Find(byte opcode) => ByOpcode[opcode];

    private static AvmInstructionDefinition Define(AvmOpcode opcode, AvmOperandFormat format, int cycles = 1) =>
        new((byte)opcode, opcode.ToString().ToUpperInvariant(), format, format switch
        {
            AvmOperandFormat.None => 1,
            AvmOperandFormat.Register => 2,
            AvmOperandFormat.RegisterPair or AvmOperandFormat.Word => 3,
            AvmOperandFormat.RegisterTriple or AvmOperandFormat.RegisterWord => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        }, cycles);
}