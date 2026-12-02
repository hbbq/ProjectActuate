using System.Collections.Generic;

namespace ProjectActuate.ActScript;

public enum HirType { Int16 }
public sealed record HirProgram(IReadOnlyList<HirSymbol> Symbols, IReadOnlyList<HirAssignment> Assignments,
    SourceSpan MainSpan);
public sealed record HirSymbol(int Id, string Name, bool IsGlobal, short? InitialValue, SourceSpan Span)
{
    public HirType Type => HirType.Int16;
}
public sealed record HirAssignment(HirSymbol Target, HirExpr Value, SourceSpan Span);
public abstract record HirExpr(SourceSpan Span)
{
    public HirType Type => HirType.Int16;
}
public sealed record HirRead(HirSymbol Symbol, SourceSpan Span) : HirExpr(Span);
public sealed record HirLiteral(short Value, SourceSpan Span) : HirExpr(Span);
public sealed record HirBinary(char Operator, HirExpr Left, HirExpr Right, SourceSpan Span, SourceSpan OperatorSpan)
    : HirExpr(Span);
