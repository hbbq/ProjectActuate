using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

public enum HirType { Int16, Int8, UInt8, UInt16, Bool, Int32, UInt32, Int64, UInt64 }
public enum BindingKind { Var, Let, Const }

public static class HirTypes
{
    public static string Spelling(this HirType type) => type.ToString().ToLowerInvariant();
    public static int ByteWidth(this HirType type) => type switch
    {
        HirType.Bool or HirType.Int8 or HirType.UInt8 => 1,
        HirType.Int16 or HirType.UInt16 => 2,
        HirType.Int32 or HirType.UInt32 => 4,
        HirType.Int64 or HirType.UInt64 => 8,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    internal static HirType FromName(SyntaxToken name) => name.Text.ToLowerInvariant() switch
    {
        "bool" => HirType.Bool, "int8" => HirType.Int8, "uint8" => HirType.UInt8,
        "int16" => HirType.Int16, "uint16" => HirType.UInt16,
        "int32" => HirType.Int32, "uint32" => HirType.UInt32,
        "int64" => HirType.Int64, "uint64" => HirType.UInt64,
        _ => throw new ScriptError("ACT-TYPE", $"Unknown scalar type '{name.Text}'.", name.Span)
    };

    public static bool IsSigned(this HirType type) =>
        type is HirType.Int8 or HirType.Int16 or HirType.Int32 or HirType.Int64;

    internal static Int128 Min(this HirType type) =>
        type.IsSigned() ? -(Int128.One << (type.ByteWidth() * 8 - 1)) : 0;

    internal static Int128 Max(this HirType type)
    {
        if (type == HirType.Bool) return 1;
        int valueBits = type.ByteWidth() * 8 - (type.IsSigned() ? 1 : 0);
        return (Int128.One << valueBits) - 1;
    }

    internal static bool Fits(this HirType type, Int128 value) => value >= type.Min() && value <= type.Max();
    internal static Int128 ConvertInteger(this HirType destination, Int128 value) => destination switch
    {
        HirType.Int8 => unchecked((sbyte)value),
        HirType.UInt8 => unchecked((byte)value),
        HirType.Int16 => unchecked((short)value),
        HirType.UInt16 => unchecked((ushort)value),
        HirType.Int32 => unchecked((int)value),
        HirType.UInt32 => unchecked((uint)value),
        HirType.Int64 => unchecked((long)value),
        HirType.UInt64 => unchecked((ulong)value),
        _ => throw new ArgumentOutOfRangeException(nameof(destination))
    };
}

public sealed record HirProgram(IReadOnlyList<HirSymbol> Symbols, IReadOnlyList<HirAssignment> Assignments,
    SourceSpan MainSpan);
public sealed record HirSymbol(int Id, string Name, bool IsGlobal, Int128? InitialValue, SourceSpan Span,
    HirType Type = HirType.Int16, BindingKind Kind = BindingKind.Var)
{
    public bool IsConst => Kind == BindingKind.Const;
}

public sealed record HirAssignment(HirSymbol Target, HirExpr Value, SourceSpan Span);
public abstract record HirExpr(SourceSpan Span, HirType Type);
public sealed record HirRead(HirSymbol Symbol, SourceSpan Span) : HirExpr(Span, Symbol.Type);
public sealed record HirLiteral(Int128 Value, SourceSpan Span, HirType Type = HirType.Int16) : HirExpr(Span, Type);
public sealed record HirBinary(string Operator, HirExpr Left, HirExpr Right, SourceSpan Span, SourceSpan OperatorSpan, HirType Type)
    : HirExpr(Span, Type);
public sealed record HirUnary(string Operator, HirExpr Operand, SourceSpan Span, SourceSpan OperatorSpan)
    : HirExpr(Span, Operand.Type);
public sealed record HirConvert(HirExpr Operand, HirType Type, SourceSpan Span, bool RequireFit = false)
    : HirExpr(Span, Type);
