using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

// Main is a single basic block. The index of a word-producing instruction is its
// int16 value ID. Store and Halt have effects but do not produce values.
public abstract record MirInstruction(SourceSpan Span);
public abstract record MirWord(SourceSpan Span) : MirInstruction(Span)
{
    public HirType Type => HirType.Int16;
}
public sealed record MirConstant(short Value, SourceSpan Span) : MirWord(Span);
public sealed record MirLoad(HirSymbol Symbol, SourceSpan Span) : MirWord(Span);
public sealed record MirBinary(char Operator, int Left, int Right, SourceSpan Span) : MirWord(Span);
public sealed record MirStore(HirSymbol Symbol, int Value, SourceSpan Span) : MirInstruction(Span);
public sealed record MirHalt(SourceSpan Span) : MirInstruction(Span);

internal static class MirLowering
{
    internal static IReadOnlyList<MirInstruction> Lower(HirProgram program)
    {
        var body = new List<MirInstruction>();
        foreach (var assignment in program.Assignments)
        {
            int value = EmitExpression(assignment.Value, body);
            body.Add(new MirStore(assignment.Target, value, assignment.Span));
        }
        body.Add(new MirHalt(program.MainSpan));
        return body.AsReadOnly();
    }

    private static int EmitExpression(HirExpr root, List<MirInstruction> body)
    {
        var pending = new Stack<(HirExpr Expression, bool AfterOperands)>();
        var values = new Stack<int>();
        pending.Push((root, false));
        while (pending.TryPop(out var next))
        {
            MirWord instruction;
            switch (next.Expression)
            {
                case HirLiteral literal:
                    instruction = new MirConstant(literal.Value, literal.Span);
                    break;
                case HirRead read:
                    instruction = new MirLoad(read.Symbol, read.Span);
                    break;
                case HirBinary binary when !next.AfterOperands:
                    pending.Push((binary, true));
                    pending.Push((binary.Right, false));
                    pending.Push((binary.Left, false));
                    continue;
                case HirBinary binary:
                    int right = values.Pop();
                    instruction = new MirBinary(binary.Operator, values.Pop(), right, binary.OperatorSpan);
                    break;
                default:
                    throw new InvalidOperationException("Unknown bound expression during MIR lowering.");
            }
            values.Push(body.Count);
            body.Add(instruction);
        }
        return values.Pop();
    }
}
