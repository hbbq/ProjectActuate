using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

internal sealed partial class Binder
{
    // Keep a bare numeral mathematical until the operator, peer, or destination supplies context.
    private readonly record struct Operand(HirExpr? Expression, Int128 Number, SourceSpan Span, bool NamedConst)
    {
        internal Operand(HirExpr expression, bool namedConst = false) : this(expression, 0, expression.Span, namedConst) { }
        internal Operand(Int128 number, SourceSpan span) : this(null, number, span, false) { }
    }

    private Operand BindExpression(ExprSyntax root, bool required = false, DeclarationSyntax? declaring = null)
    {
        var pending = new Stack<(ExprSyntax Node, bool AfterOperands)>();
        var values = new Stack<Operand>();
        pending.Push((root, false));
        while (pending.TryPop(out var next))
        {
            switch (next.Node)
            {
                case MatchValueSyntax match:
                    values.Push(new Operand(BindMatchValue(match.Match,required,declaring)));
                    break;
                case ValueIfSyntax choice:
                    _hasValueChoice = true;
                    var tests = choice.Conditions.Select(c => Materialize(BindExpression(c, required, declaring))).ToArray();
                    foreach (var test in tests) RequireBool(test);
                    var arms = Join(choice.Values.Select(v => BindExpression(v, required, declaring)).ToArray(), choice.Span);
                    values.Push(new Operand(new HirChoice(tests, arms, arms[0].Type, choice.Span)));
                    break;
                case LiteralSyntax literal:
                    values.Push(new Operand(ReadNumeral(literal), literal.Span));
                    break;
                case BoolSyntax boolean:
                    values.Push(new Operand(new HirLiteral(boolean.Value ? 1 : 0, boolean.Span, HirType.Bool)));
                    break;
                case NameSyntax name:
                    values.Push(ReadName(name.Name, required, declaring));
                    break;
                case GroupSyntax group:
                    pending.Push((group.Inner, false));
                    break;
                case UnarySyntax unary when !next.AfterOperands:
                    pending.Push((unary, true));
                    pending.Push((unary.Operand, false));
                    break;
                case UnarySyntax unary:
                    var operand = Materialize(values.Pop());
                    string op = unary.Operator.Text.ToLowerInvariant();
                    if (op == "not") RequireBool(operand);
                    else if (op is "+" or "-" or "~") RequireInteger(operand);
                    else throw UnsupportedOperator(op, unary.Operator.Span);
                    values.Push(new Operand(new HirUnary(op, operand, unary.Span, unary.Operator.Span)));
                    break;
                case CastSyntax cast when !next.AfterOperands:
                    pending.Push((cast, true));
                    pending.Push((cast.Operand, false));
                    break;
                case CastSyntax cast:
                    values.Push(new Operand(ExplicitCast(values.Pop(), HirTypes.FromName(cast.TypeName), cast.Span)));
                    break;
                case BinarySyntax binary when !next.AfterOperands:
                    pending.Push((binary, true));
                    pending.Push((binary.Right, false));
                    pending.Push((binary.Left, false));
                    break;
                case BinarySyntax binary:
                    var right = values.Pop();
                    var left = values.Pop();
                    values.Push(new Operand(BindBinary(binary.Operator.Text.ToLowerInvariant(),
                        left, right, binary.Span, binary.Operator.Span)));
                    break;
                default:
                    throw new InvalidOperationException("Unknown expression in the syntax tree.");
            }
        }
        return values.Pop();
    }

    private Operand ReadName(SyntaxToken name, bool required, DeclarationSyntax? declaring)
    {
        if (!_names.TryGetValue(name.Text, out var symbol))
        {
            if (required && _globals.TryGetValue(name.Text, out var global))
            {
                if (global.Keyword.Text.Equals("const", StringComparison.OrdinalIgnoreCase))
                    throw new ScriptError("ACT-NAME", $"A required initializer may refer only to earlier constants. '{name.Text}' is not yet available.",
                        name.Span, global.Name.Span);
                throw NonConstant(name, global.Name.Span);
            }
            if (declaring != null && name.Text.Equals(declaring.Name.Text, StringComparison.OrdinalIgnoreCase))
            {
                if (required) throw Unknown(name);
                if (_straightLineAssigned == null)
                {
                    var error=new HirUninferred(name.Text,name.Span,declaring.Name.Span);
                    _inferenceErrors.Add(error);
                    return new Operand(error);
                }
                throw new ScriptError("ACT-UNASSIGNED", $"'{name.Text}' is read before assignment.", name.Span, declaring.Name.Span);
            }
            throw Unknown(name);
        }
        if (symbol.IsConst)
            return new Operand(new HirLiteral(symbol.InitialValue!.Value, name.Span, symbol.Type), namedConst: true);
        if (required) throw NonConstant(name, symbol.Span);
        CheckStraightLineRead(symbol, name.Span);
        return new Operand(new HirRead(symbol, name.Span));
    }

    private static ScriptError NonConstant(SyntaxToken name, SourceSpan declaration) =>
        new("ACT-NONCONST-INIT", $"Required constant evaluation cannot read stored binding '{name.Text}'.",
            name.Span, declaration);

    private static HirExpr WithPeer(Operand value, HirType? peer)
    {
        if (value.Expression != null) return value.Expression;
        if (peer is { } type && type != HirType.Bool && type.Fits(value.Number))
            return Materialize(value, type);
        return Materialize(value);
    }

    private static HirExpr Materialize(Operand value, HirType? context = null)
    {
        if (value.Expression is { } typed) return typed;
        if (context == HirType.Bool)
            throw new ScriptError("ACT-TYPE", "An integer literal cannot be used as bool.", value.Span);
        HirType type = context ?? InferLiteralType(value.Number, value.Span);
        if (!type.Fits(value.Number)) throw RangeError(type, value.Span);
        return new HirLiteral(value.Number, value.Span, type);
    }

    private static HirType InferLiteralType(Int128 value, SourceSpan span)
    {
        if (HirType.Int16.Fits(value)) return HirType.Int16;
        if (HirType.Int32.Fits(value)) return HirType.Int32;
        if (HirType.Int64.Fits(value)) return HirType.Int64;
        throw new ScriptError("ACT-CONST-RANGE", "The literal exceeds the largest inferred signed integer type.", span);
    }

    private static HirExpr ExplicitCast(Operand value, HirType destination, SourceSpan span)
    {
        if (destination == HirType.Bool || value.Expression?.Type == HirType.Bool)
            throw new ScriptError("ACT-TYPE", "Explicit integer casts require integer source and destination types.", span);
        if (value.Expression is { } expression)
            return new HirConvert(expression, destination, span);

        // A directly converted numeral needs no intermediate runtime storage, including int16(0xFFFF).
        if (!destination.Fits(value.Number) && value.Number > long.MaxValue)
            throw new ScriptError("ACT-CONST-RANGE", "This literal needs a fitting unsigned context before the cast.", value.Span);
        return new HirLiteral(destination.ConvertInteger(value.Number), span, destination);
    }

    private static HirExpr Implicit(Operand value, HirType destination)
    {
        var expr = Materialize(value, destination);
        if (expr.Type == destination) return expr;
        RequireIntegerConversion(expr, destination);
        if (value.NamedConst && expr is HirLiteral constant)
        {
            if (!destination.Fits(constant.Value)) throw RangeError(destination, value.Span);
        }
        else if (!destination.Fits(expr.Type.Min()) || !destination.Fits(expr.Type.Max()))
            throw new ScriptError("ACT-TYPE",
                $"A {expr.Type.Spelling()} value cannot implicitly convert to {destination.Spelling()}. An explicit integer cast is required.", value.Span);
        return ConvertTo(expr, destination, value.Span);
    }

    private static HirExpr ConvertTo(HirExpr expression, HirType type, SourceSpan span) =>
        expression.Type == type ? expression : new HirConvert(expression, type, span);

    private static void RequireIntegerConversion(HirExpr source, HirType destination)
    {
        if (source.Type == HirType.Bool || destination == HirType.Bool)
            throw new ScriptError("ACT-TYPE", $"Cannot convert {source.Type.Spelling()} to {destination.Spelling()}.", source.Span);
    }

    private static void RequireInteger(HirExpr operand)
    {
        if (operand.Type == HirType.Bool)
            throw new ScriptError("ACT-TYPE", "Expected an integer operand.", operand.Span);
    }

    private static void RequireBool(HirExpr operand)
    {
        if (operand.Type != HirType.Bool)
            throw new ScriptError("ACT-TYPE", "Logical operators require bool operands.", operand.Span);
    }

    private static ScriptError UnsupportedOperator(string op, SourceSpan span) =>
        new("ACT-UNSUPPORTED", $"Operator '{op}' is unsupported in this compiler.", span);

    private static HirBinary BindBinary(string op, Operand left, Operand right, SourceSpan span, SourceSpan operatorSpan)
    {
        if (op is "<<" or ">>")
        {
            var value = Materialize(left);
            RequireInteger(value);
            return new(op, value, ShiftCount(right, value.Type), span, operatorSpan, value.Type);
        }

        var lhs = WithPeer(left, right.Expression?.Type);
        var rhs = WithPeer(right, left.Expression?.Type);
        if (op is "and" or "or" or "xor" ||
            (op is "==" or "!=" && (lhs.Type == HirType.Bool || rhs.Type == HirType.Bool)))
        {
            RequireBool(lhs);
            RequireBool(rhs);
            return new(op, lhs, rhs, span, operatorSpan, HirType.Bool);
        }

        RequireInteger(lhs);
        RequireInteger(rhs);
        if (op is "&" or "|" or "^")
        {
            if (lhs.Type != rhs.Type)
                throw new ScriptError("ACT-TYPE", $"'{op}' requires identical integer types, found {lhs.Type.Spelling()} and {rhs.Type.Spelling()}.", operatorSpan);
            return new(op, lhs, rhs, span, operatorSpan, lhs.Type);
        }

        bool comparison = op is "==" or "!=" or "<" or "<=" or ">" or ">=";
        if (!comparison && op is not ("+" or "-" or "*" or "/" or "mod"))
            throw UnsupportedOperator(op, operatorSpan);
        var common = CommonInteger(lhs.Type, rhs.Type, operatorSpan);
        return new(op, ConvertTo(lhs, common, lhs.Span), ConvertTo(rhs, common, rhs.Span), span, operatorSpan,
            comparison ? HirType.Bool : common);
    }

    private static HirExpr[] Join(Operand[] operands, SourceSpan span)
    {
        var peers = operands.Where(o => o.Expression != null).Select(o => o.Expression!.Type).Distinct().ToArray();
        var values = operands.Select(o => WithPeer(o, peers.Length == 1 ? peers[0] : null)).ToArray();
        var types = values.Select(v => v.Type).Distinct().ToArray();
        if (types.Length == 1) return values;
        if (types.Contains(HirType.Bool)) throw new ScriptError("ACT-TYPE", "Incompatible boolean and integer arms.", span);
        var common = types.Aggregate((a, b) => CommonInteger(a, b, span));
        return values.Select(v => ConvertTo(v, common, v.Span)).ToArray();
    }

    private static HirType CommonInteger(HirType left, HirType right, SourceSpan operatorSpan)
    {
        // A signed candidate's lower bound expands with its width. Cover the
        // complete ranges, even when one operand happens to be a small constant.
        ReadOnlySpan<HirType> candidates = left.IsSigned() || right.IsSigned()
            ? [HirType.Int16, HirType.Int32, HirType.Int64]
            : [HirType.UInt16, HirType.UInt32, HirType.UInt64];
        Int128 low = Int128.Min(left.Min(), right.Min());
        Int128 high = Int128.Max(left.Max(), right.Max());
        foreach (var type in candidates)
            if (type.Fits(low) && type.Fits(high))
                return type;
        throw new ScriptError("ACT-TYPE",
            $"No common integer type contains the full ranges of {left.Spelling()} and {right.Spelling()}.", operatorSpan);
    }

    private static HirExpr ShiftCount(Operand count, HirType valueType)
    {
        if (count.Expression is { } expression)
        {
            RequireInteger(expression);
            if (!expression.Type.IsSigned()) return expression;
            if (!count.NamedConst || expression is not HirLiteral literal)
                throw new ScriptError("ACT-TYPE",
                    "Use an unsigned shift-count expression, a nonnegative integer literal or a nonnegative named const.", count.Span);
            return ConstantCount(literal.Value);
        }
        return ConstantCount(count.Number);

        HirExpr ConstantCount(Int128 magnitude)
        {
            if (magnitude < 0)
                throw new ScriptError("ACT-CONST-RANGE", "A constant shift count cannot be negative.", count.Span);
            // Compare the full magnitude before encoding a direct count. For
            // counts above 65535, W selects the specified oversized result
            // for every supported W, preserving the existing native listing.
            int amount = magnitude > ushort.MaxValue ? valueType.ByteWidth() * 8 : (int)magnitude;
            return new HirLiteral(amount, count.Span, HirType.UInt16);
        }
    }

    internal static ScriptError RangeError(HirType type, SourceSpan span) =>
        new("ACT-CONST-RANGE", FormattableString.Invariant(
            $"The value is outside the {type.Spelling()} range {type.Min()} through {type.Max()}."), span);

    private static Int128 ReadNumeral(LiteralSyntax literal)
    {
        ReadOnlySpan<char> digits = literal.Digits.Text;
        int radix = 10;
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) radix = 16;
        if (digits.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) radix = 2;
        if (radix != 10) digits = digits[2..];
        Int128 value = 0;
        Int128 limit = literal.Negative ? -(Int128)long.MinValue : ulong.MaxValue;
        foreach (char digit in digits)
        {
            if (digit == '_') continue; // Lexer already validated separator placement and radix digits.
            int part = char.IsAsciiDigit(digit) ? digit - '0' : char.ToUpperInvariant(digit) - 'A' + 10;
            value = value * radix + part;
            if (value > limit)
                throw new ScriptError("ACT-CONST-RANGE", "The literal exceeds the supported mathematical integer range.", literal.Span);
        }
        return literal.Negative ? -value : value;
    }
}
