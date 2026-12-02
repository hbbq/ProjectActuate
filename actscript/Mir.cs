using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

// The instruction index names one typed scalar value, including multiword
// integers. Selection into machine registers and limbs happens in LIR.
public abstract record MirInstruction(SourceSpan Span)
{
    public string? FlowRole { get; init; }
}
public abstract record MirWord(SourceSpan Span, HirType Type = HirType.Int16) : MirInstruction(Span);
public sealed record MirConstant(Int128 Value, SourceSpan Span, HirType Type = HirType.Int16) : MirWord(Span, Type);
internal sealed record MirUninferred(HirUninferred Error) : MirWord(Error.Span,Error.Type);
public sealed record MirLoad(HirSymbol Symbol, SourceSpan Span) : MirWord(Span, Symbol.Type);
public sealed record MirBinary(string Operator, int Left, int Right, SourceSpan Span, HirType Type = HirType.Int16)
    : MirWord(Span, Type);
public sealed record MirUnary(string Operator, int Operand, SourceSpan Span, HirType Type) : MirWord(Span, Type);
public sealed record MirConvert(int Operand, SourceSpan Span, HirType Type) : MirWord(Span, Type);
public sealed record MirStore(HirSymbol Symbol, int Value, SourceSpan Span) : MirInstruction(Span);
public sealed record MirDeclare(HirSymbol Symbol, SourceSpan Span) : MirInstruction(Span);
public sealed record MirLeaveScope(IReadOnlyList<int> Locals, SourceSpan Span) : MirInstruction(Span);
public abstract record MirTerminator(SourceSpan Span) : MirInstruction(Span);
public sealed record MirHalt(SourceSpan Span, MainExit Kind = MainExit.Falloff) : MirTerminator(Span);
public sealed record MirTripInit(HirSymbol Counter, Int128 Trips, int Header, int Body, int Latch, int Exit, SourceSpan Span) : MirInstruction(Span);
public sealed record MirTripAdvance(HirSymbol Counter, int More, int Exit, SourceSpan Span) : MirTerminator(Span);
public sealed record MirJump(int Target, SourceSpan Span) : MirTerminator(Span);
public sealed record MirTest(int Condition, int WhenTrue, int WhenFalse, SourceSpan Span) : MirTerminator(Span);

// Main starts in block 0. A short-circuit branch has a fall-through RHS and a
// bypass edge directly to the typed merge. The RHS's final block falls through
// to the same merge, including when nested logical operators create more blocks.
public sealed record MirBlock(int Block, SourceSpan Span) : MirInstruction(Span);
public sealed record MirBranch(int Condition, bool BranchOnTrue, int BypassBlock, int RightBlock, SourceSpan Span)
    : MirTerminator(Span);
public sealed record MirIncoming(int Predecessor, int Value);
public sealed record MirMerge(IReadOnlyList<MirIncoming> Incoming, SourceSpan Span, HirType Type) : MirWord(Span, Type)
{
    // The existing short-circuit encoding supplies bypass and RHS in this order.
    public MirMerge(int bypassPredecessor, int bypassValue, int rightPredecessor, int rightValue,
        SourceSpan span, HirType type = HirType.Bool) : this(
            [new(bypassPredecessor, bypassValue), new(rightPredecessor, rightValue)], span, type) { }
    public int BypassPredecessor => Incoming[0].Predecessor;
    public int BypassValue => Incoming[0].Value;
    public int RightPredecessor => Incoming[1].Predecessor;
    public int RightValue => Incoming[1].Value;
}

internal sealed class MirLowering
{
    private readonly List<MirInstruction> _body = [];
    private readonly Dictionary<int, (int Again, int Exit)> _loops = [];
    private readonly Dictionary<string,int> _labels = new(StringComparer.OrdinalIgnoreCase);
    private bool _hasLabels;
    private int LabelId(string name)
    {
        if (!_labels.TryGetValue(name,out int id)) _labels.Add(name,id=_nextBlock++);
        return id;
    }
    private int _currentBlock;
    private int _nextBlock = 1;

    internal static IReadOnlyList<MirInstruction> Lower(HirProgram program)
    {
        var lowering = new MirLowering { _hasLabels=program.HasLabels };
        lowering.EmitBlock(program.Body);
        if (program.HasLabels || !program.Body.EndsPath)
            lowering._body.Add(new MirHalt(program.FalloffSpan));
        return lowering._body.AsReadOnly();
    }

    // All source has been bound, including the suffix after an unconditional exit.
    private void EmitBlock(HirBlock block)
    {
        List<int> locals = [];
        foreach (var statement in block.Statements)
        {
            switch (statement)
            {
                case HirDeclare declaration:
                    locals.Add(declaration.Symbol.Id);
                    _body.Add(new MirDeclare(declaration.Symbol, declaration.Span));
                    break;
                case HirAssignment assignment:
                    int value = EmitExpression(assignment.Value);
                    _body.Add(new MirStore(assignment.Target, value, assignment.Span) { FlowRole=assignment.FlowRole });
                    break;
                case HirBlock nested:
                    EmitBlock(nested);
                    break;
                case HirIf branch:
                    EmitIf(branch);
                    break;
                case HirLabel label:
                    int location = LabelId(label.Name);
                    _body.Add(new MirJump(location,label.Span));
                    EnterBlock(location,label.Span,"label");
                    break;
                case HirGoto jump:
                    int destination = LabelId(jump.Name);
                    if (jump.Guard == null) _body.Add(new MirJump(destination,jump.Span) { FlowRole="goto" });
                    else
                    {
                        int resume = _nextBlock++;
                        Test(jump.Guard,resume);
                        _body.Add(new MirJump(destination,jump.Span) { FlowRole="goto" });
                        EnterBlock(resume,jump.Span);
                    }
                    break;
                case HirLoop loop:
                    EmitLoop(loop);
                    break;
                case HirTransfer transfer:
                    var targets = _loops[transfer.Loop];
                    int target = transfer.Continue ? targets.Again : targets.Exit;
                    if (transfer.Guard == null) _body.Add(new MirJump(target, transfer.Span) { FlowRole=transfer.Continue ? "continue" : "break" });
                    else
                    {
                        int resume = _nextBlock++;
                        Test(transfer.Guard, resume);
                        _body.Add(new MirJump(target, transfer.Span) { FlowRole=transfer.Continue ? "continue" : "break" });
                        EnterBlock(resume, transfer.Span);
                    }
                    break;
                case HirExit exit:
                    if (exit.Guard is null)
                    {
                        _body.Add(new MirHalt(exit.Span, exit.Kind));
                        break;
                    }
                    int next = _nextBlock++;
                    Test(exit.Guard, next);
                    _body.Add(new MirHalt(exit.Span, exit.Kind));
                    EnterBlock(next, exit.Span);
                    break;
                default:
                    throw new InvalidOperationException("Unknown HIR statement.");
            }
            if (statement.EndsPath)
            {
                if (!_hasLabels) return;
                // Later labels may acquire incoming edges. Start a detached
                // continuation only when the previous instruction terminated.
                if (_body[^1] is MirTerminator) EnterBlock(_nextBlock++,statement.Span);
            }
        }
        if (locals.Count > 0) _body.Add(new MirLeaveScope(locals, block.Span));
    }

    private void EmitLoop(HirLoop loop)
    {
        int header = _nextBlock++, body = _nextBlock++, exit = _nextBlock++;
        int advance = loop.Advance == null ? -1 : _nextBlock++;
        _loops.Add(loop.Id, (advance >= 0 ? advance : loop.Kind == LoopKind.Forever ? body : header, exit));
        if (loop.Countdown is { } counter)
            _body.Add(new MirTripInit(counter, loop.StaticTrips!.Value, header, body, advance, exit, loop.Span) { FlowRole="trip-initialize" });
        _body.Add(new MirJump(loop.Kind == LoopKind.While ? header : body, loop.Span));
        if (loop.Kind == LoopKind.While)
        {
            EnterBlock(header, loop.Span,"loop-test");
            int condition = EmitExpression(loop.Condition!);
            _body.Add(new MirTest(condition, body, exit, loop.Condition!.Span));
        }
        EnterBlock(body, loop.Span,"loop-body");
        EmitBlock(loop.Body);
        if (_hasLabels || !loop.Body.EndsPath) _body.Add(new MirJump(_loops[loop.Id].Again, loop.Span));
        if (loop.Advance is { } advancement)
        {
            EnterBlock(advance, loop.Span,"loop-advance");
            if (loop.Countdown is { } remaining)
            {
                int more = _nextBlock++;
                _body.Add(new MirTripAdvance(remaining, more, exit, loop.Span) { FlowRole="trip-advance" });
                EnterBlock(more, loop.Span);
            }
            EmitBlock(advancement);
            if (_hasLabels || !advancement.EndsPath) _body.Add(new MirJump(header, loop.Span));
        }
        if (loop.Kind == LoopKind.Until)
        {
            EnterBlock(header, loop.Span,"loop-test");
            int condition = EmitExpression(loop.Condition!);
            _body.Add(new MirTest(condition, exit, body, loop.Condition!.Span));
        }
        _loops.Remove(loop.Id);
        EnterBlock(exit, loop.Span,"loop-exit");
    }

    private void Test(HirExpr guard, int whenFalse)
    {
        int value = EmitExpression(guard);
        int whenTrue = _nextBlock++;
        _body.Add(new MirTest(value, whenTrue, whenFalse, guard.Span));
        EnterBlock(whenTrue, guard.Span);
    }

    private void EmitIf(HirIf branch)
    {
        int join = _nextBlock++;
        foreach (var arm in branch.Arms)
        {
            int next = _nextBlock++;
            Test(arm.Condition, next);
            EmitBlock(arm.Body);
            if (_hasLabels || !arm.Body.EndsPath)
                _body.Add(new MirJump(join, arm.Body.Span));
            EnterBlock(next, arm.Condition.Span);
        }
        if (branch.Otherwise is { } otherwise) EmitBlock(otherwise);
        if (_hasLabels || branch.Otherwise?.EndsPath != true)
            _body.Add(new MirJump(join, branch.Span));
        if (_hasLabels || !branch.EndsPath) EnterBlock(join, branch.Span);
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
                case HirMatchValue match:
                    int subject = EmitExpression(match.Subject);
                    _body.Add(new MirStore(match.Capture!,subject,match.Subject.Span) { FlowRole="match-subject" });
                    pending.Push(new(match.Dispatch));
                    continue;
                case HirChoice choice:
                    int target = _nextBlock++;
                    List<MirIncoming> incoming = [];
                    for (int i = 0; i < choice.Values.Count; i++)
                    {
                        int nextArm = _nextBlock++;
                        if (i < choice.Conditions.Count) Test(choice.Conditions[i], nextArm);
                        int selected = EmitExpression(choice.Values[i]);
                        incoming.Add(new(_currentBlock, selected));
                        _body.Add(new MirJump(target, choice.Values[i].Span));
                        if (i < choice.Conditions.Count) EnterBlock(nextArm, choice.Span);
                    }
                    EnterBlock(target, choice.Span);
                    instruction = new MirMerge(incoming, choice.Span, choice.Type);
                    break;
                case HirUninferred missing:
                    instruction=new MirUninferred(missing);
                    break;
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
                    _body.Add(new MirJump(branch.BypassBlock, logical.OperatorSpan));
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

    private void EnterBlock(int block, SourceSpan span,string? role=null)
    {
        _currentBlock = block;
        _body.Add(new MirBlock(block, span) { FlowRole=role });
    }
}
