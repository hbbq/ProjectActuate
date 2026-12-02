using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

internal static class ConstantEvaluator
{
    internal const int NodeLimit = 65_536;
    private enum Stage { Enter, AfterOperands, AfterLogicalLeft }

    // All supported mathematical inputs fit in 64 unsigned or signed bits.
    // Int128 represents every typed result and every intermediate except a
    // product of two uint64 operands, which has its own unsigned accumulator.
    internal static Int128 Evaluate(HirExpr root)
    {
        int evaluatedNodes = 0;
        return Evaluate(root, ref evaluatedNodes);
    }

    private static Int128 Evaluate(HirExpr root, ref int evaluatedNodes)
    {
        var pending = new Stack<(HirExpr Node, Stage Stage)>();
        var values = new Stack<Int128>();

        pending.Push((root, Stage.Enter));
        while (pending.TryPop(out var next))
        {
            if (next.Stage == Stage.Enter && ++evaluatedNodes > NodeLimit)
                throw new ScriptError("ACT-CONST-LIMIT", $"Required initializer exceeded its {NodeLimit} evaluated HIR node limit.", next.Node.Span);
            switch (next.Node)
            {
                case HirMatchValue match:
                    var subject = Evaluate(match.Subject,ref evaluatedNodes);
                    int selected = 0;
                    while (selected < match.Cases.Count && match.Cases[selected].Count != 0 &&
                        !match.Cases[selected].Any(item => item.Low <= subject && subject <= item.High)) selected++;
                    pending.Push((match.Values[selected],Stage.Enter));
                    break;
                case HirChoice choice:
                    int arm = 0;
                    while (arm < choice.Conditions.Count && Evaluate(choice.Conditions[arm], ref evaluatedNodes) == 0) arm++;
                    pending.Push((choice.Values[arm], Stage.Enter));
                    break;
                case HirLiteral literal:
                    values.Push(literal.Value);
                    break;
                case HirBinary { Operator: "and" or "or" } logical when next.Stage == Stage.Enter:
                    pending.Push((logical, Stage.AfterLogicalLeft));
                    pending.Push((logical.Left, Stage.Enter));
                    break;
                case HirBinary logical when next.Stage == Stage.AfterLogicalLeft:
                    // A bypass yields the already-evaluated left bool. Otherwise the result
                    // is exactly the right bool, and only this path charges its node budget.
                    bool evaluateRight = logical.Operator == "and" ? values.Peek() != 0 : values.Peek() == 0;
                    if (evaluateRight)
                    {
                        values.Pop();
                        pending.Push((logical.Right, Stage.Enter));
                    }
                    break;
                case HirBinary binary when next.Stage == Stage.Enter:
                    pending.Push((binary, Stage.AfterOperands));
                    pending.Push((binary.Right, Stage.Enter));
                    pending.Push((binary.Left, Stage.Enter));
                    break;
                case HirBinary binary:
                    Int128 right = values.Pop();
                    Int128 left = values.Pop();
                    values.Push(EvaluateBinary(binary, left, right));
                    break;
                case HirUnary unary when next.Stage == Stage.Enter:
                    pending.Push((unary, Stage.AfterOperands));
                    pending.Push((unary.Operand, Stage.Enter));
                    break;
                case HirUnary unary:
                    Int128 operand = values.Pop();
                    values.Push(unary.Operator switch
                    {
                        "+" => operand,
                        "-" => CheckRange(unary.Type, -operand, unary.OperatorSpan),
                        "~" => unary.Type.ConvertInteger(~operand),
                        "not" => operand == 0 ? 1 : 0,
                        _ => throw new InvalidOperationException("Unknown bound unary operator.")
                    });
                    break;
                case HirConvert cast when next.Stage == Stage.Enter:
                    pending.Push((cast, Stage.AfterOperands));
                    pending.Push((cast.Operand, Stage.Enter));
                    break;
                case HirConvert cast:
                    Int128 source = values.Pop();
                    values.Push(cast.RequireFit ? CheckRange(cast.Type, source, cast.Span) : cast.Type.ConvertInteger(source));
                    break;
                default:
                    throw new InvalidOperationException("Required initializer contains a runtime HIR node.");
            }
        }
        return values.Pop();
    }

    private static Int128 EvaluateBinary(HirBinary binary, Int128 left, Int128 right)
    {
        if (right == 0 && binary.Operator is "/" or "mod")
            throw new ScriptError("ACT-CONST-DIVZERO", "A reached required operation has a zero divisor.", binary.OperatorSpan);
        int width = binary.Left.Type.ByteWidth() * 8;
        return binary.Operator switch
        {
            "+" => CheckRange(binary.Type, left + right, binary.OperatorSpan),
            "-" => CheckRange(binary.Type, left - right, binary.OperatorSpan),
            "*" => CheckedProduct(binary.Type, left, right, binary.OperatorSpan),
            "/" => CheckRange(binary.Type, left / right, binary.OperatorSpan),
            "mod" => left % right,
            "==" => left == right ? 1 : 0,
            "!=" => left != right ? 1 : 0,
            "<" => left < right ? 1 : 0,
            "<=" => left <= right ? 1 : 0,
            ">" => left > right ? 1 : 0,
            ">=" => left >= right ? 1 : 0,
            "xor" => left ^ right,
            "&" => binary.Type.ConvertInteger(left & right),
            "|" => binary.Type.ConvertInteger(left | right),
            "^" => binary.Type.ConvertInteger(left ^ right),
            "<<" => right >= width ? 0 : binary.Type.ConvertInteger(left << (int)right),
            ">>" => right >= width ? (left < 0 ? -1 : 0) : left >> (int)right,
            _ => throw new InvalidOperationException("Unknown bound binary operator.")
        };
    }

    private static Int128 CheckedProduct(HirType type, Int128 left, Int128 right, SourceSpan span)
    {
        if (type != HirType.UInt64) return CheckRange(type, left * right, span);
        UInt128 product = (UInt128)left * (UInt128)right;
        if (product > ulong.MaxValue) throw Binder.RangeError(type, span);
        return (Int128)product;
    }

    private static Int128 CheckRange(HirType type, Int128 value, SourceSpan span) =>
        type.Fits(value) ? value : throw Binder.RangeError(type, span);
}
