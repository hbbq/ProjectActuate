using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

// The instruction index names one typed scalar value, including multiword
// integers. Selection into machine registers and limbs happens in LIR.
public abstract record MirInstruction(SourceSpan Span);
public abstract record MirWord(SourceSpan Span, HirType Type = HirType.Int16) : MirInstruction(Span);
public sealed record MirConstant(Int128 Value, SourceSpan Span, HirType Type = HirType.Int16) : MirWord(Span, Type);
public sealed record MirLoad(HirSymbol Symbol, SourceSpan Span) : MirWord(Span, Symbol.Type);
public sealed record MirBinary(string Operator, int Left, int Right, SourceSpan Span, HirType Type = HirType.Int16)
    : MirWord(Span, Type);
public sealed record MirUnary(string Operator, int Operand, SourceSpan Span, HirType Type) : MirWord(Span, Type);
public sealed record MirConvert(int Operand, SourceSpan Span, HirType Type) : MirWord(Span, Type);
public sealed record MirStore(HirSymbol Symbol, int Value, SourceSpan Span) : MirInstruction(Span);
public sealed record MirHalt(SourceSpan Span) : MirInstruction(Span);

// Main starts in block 0. A short-circuit branch has a fall-through RHS and a
// bypass edge directly to the typed merge. The RHS's final block falls through
// to the same merge, including when nested logical operators create more blocks.
public sealed record MirBlock(int Block, SourceSpan Span) : MirInstruction(Span);
public sealed record MirBranch(int Condition, bool BranchOnTrue, int BypassBlock, int RightBlock, SourceSpan Span)
    : MirInstruction(Span);
public sealed record MirMerge(int BypassPredecessor, int BypassValue, int RightPredecessor, int RightValue,
    SourceSpan Span, HirType Type = HirType.Bool) : MirWord(Span, Type);

internal sealed class MirLowering
{
    private readonly List<MirInstruction> _body = [];
    private int _currentBlock;
    private int _nextBlock = 1;

    internal static IReadOnlyList<MirInstruction> Lower(HirProgram program)
    {
        var lowering = new MirLowering();
        foreach (var assignment in program.Assignments)
        {
            int value = lowering.EmitExpression(assignment.Value);
            lowering._body.Add(new MirStore(assignment.Target, value, assignment.Span));
        }
        lowering._body.Add(new MirHalt(program.MainSpan));
        return lowering._body.AsReadOnly();
    }

    private enum Stage { Enter, AfterOperands, AfterCondition, AfterRight }
    private readonly record struct Work(HirExpr Expr, Stage Stage = Stage.Enter,
        int BranchIndex = -1, int BypassPredecessor = -1);

    private int EmitExpression(HirExpr root)
    {
        var pending = new Stack<Work>();
        var values = new Stack<int>();
        pending.Push(new(root));
        while (pending.TryPop(out var next))
        {
            MirWord instruction;
            switch (next.Expr)
            {
                case HirLiteral literal:
                    instruction = new MirConstant(literal.Value, literal.Span, literal.Type);
                    break;
                case HirRead read:
                    instruction = new MirLoad(read.Symbol, read.Span);
                    break;
                case HirBinary { Operator: "and" or "or" } logical when next.Stage == Stage.Enter:
                    pending.Push(new(logical, Stage.AfterCondition));
                    pending.Push(new(logical.Left));
                    continue;
                case HirBinary logical when next.Stage == Stage.AfterCondition:
                    int condition = values.Pop();
                    int rightBlock = _nextBlock++;
                    int join = _nextBlock++;
                    pending.Push(new(logical, Stage.AfterRight, _body.Count, _currentBlock));
                    _body.Add(new MirBranch(condition, logical.Operator == "or", join, rightBlock, logical.OperatorSpan));
                    EnterBlock(rightBlock, logical.OperatorSpan);
                    pending.Push(new(logical.Right));
                    continue;
                case HirBinary logical when next.Stage == Stage.AfterRight:
                    var branch = (MirBranch)_body[next.BranchIndex];
                    int rightPredecessor = _currentBlock;
                    EnterBlock(branch.BypassBlock, logical.OperatorSpan);
                    instruction = new MirMerge(next.BypassPredecessor, branch.Condition, rightPredecessor,
                        values.Pop(), logical.OperatorSpan);
                    break;
                case HirBinary binary when next.Stage == Stage.Enter:
                    pending.Push(new(binary, Stage.AfterOperands));
                    pending.Push(new(binary.Right));
                    pending.Push(new(binary.Left));
                    continue;
                case HirBinary binary:
                    int right = values.Pop();
                    instruction = new MirBinary(binary.Operator, values.Pop(), right, binary.OperatorSpan, binary.Type);
                    break;
                case HirUnary unary when next.Stage == Stage.Enter:
                    pending.Push(new(unary, Stage.AfterOperands));
                    pending.Push(new(unary.Operand));
                    continue;
                case HirUnary unary:
                    instruction = new MirUnary(unary.Operator, values.Pop(), unary.OperatorSpan, unary.Type);
                    break;
                case HirConvert convert when next.Stage == Stage.Enter:
                    pending.Push(new(convert, Stage.AfterOperands));
                    pending.Push(new(convert.Operand));
                    continue;
                case HirConvert convert:
                    instruction = new MirConvert(values.Pop(), convert.Span, convert.Type);
                    break;
                default:
                    throw new InvalidOperationException("Unknown bound expression during MIR lowering.");
            }
            values.Push(_body.Count);
            _body.Add(instruction);
        }
        return values.Pop();
    }

    private void EnterBlock(int block, SourceSpan span)
    {
        _currentBlock = block;
        _body.Add(new MirBlock(block, span));
    }
}
