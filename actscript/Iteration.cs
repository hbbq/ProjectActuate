namespace ProjectActuate.ActScript;

internal sealed partial class Binder
{
    private HirSymbol PrivateSlot(string role, HirType type, SourceSpan span)
    {
        var slot = new HirSymbol(_symbols.Count, $"$ {role} {_symbols.Count}", false, null, span, type,
            BindingKind.Let, _scope)
        { Hidden = true };
        _symbols.Add(slot);
        return slot;
    }

    private static bool ConstantEligible(HirExpr root)
    {
        var pending = new Stack<HirExpr>();
        pending.Push(root);
        while (pending.TryPop(out var expr))
            switch (expr)
            {
                case HirRead: return false;
                case HirLiteral: break;
                case HirBinary b: pending.Push(b.Left); pending.Push(b.Right); break;
                case HirUnary u: pending.Push(u.Operand); break;
                case HirConvert c: pending.Push(c.Operand); break;
                case HirMatchValue match:
                    pending.Push(match.Subject);
                    foreach (var arm in match.Values) pending.Push(arm);
                    break;
                case HirChoice choice:
                    foreach (var arm in choice.Values) pending.Push(arm);
                    foreach (var condition in choice.Conditions) pending.Push(condition);
                    break;
                default: return false;
            }
        return true;
    }

    private static HirExpr TripOperand(HirExpr expr, bool step)
    {
        RequireInteger(expr);
        if (!ConstantEligible(expr)) return expr;
        var value = ConstantEvaluator.Evaluate(expr);
        if (step ? value == 0 : value < 0)
            throw new ScriptError("ACT-CONST-RANGE", step ? "A constant range step cannot be zero." : "A constant count cannot be negative.", expr.Span);
        return new HirLiteral(value, expr.Span, expr.Type);
    }

    private static HirType Unsigned(HirType type) => type.ByteWidth() switch
    {
        1 => HirType.UInt8,
        2 => HirType.UInt16,
        4 => HirType.UInt32,
        _ => HirType.UInt64
    };

    // Recognize only literals and explicit/safe conversions. Other runtime
    // endpoints keep their ordinary evaluation and receive no static trip proof.
    private static Int128? KnownEndpoint(HirExpr expr)
    {
        var conversions = new Stack<HirType>();
        while (expr is HirConvert cast)
        {
            conversions.Push(cast.Type);
            expr = cast.Operand;
        }
        if (expr is not HirLiteral literal) return null;
        var value = literal.Value;
        while (conversions.TryPop(out var type)) value = type.ConvertInteger(value);
        return value;
    }

    private HirBlock BindIteration(IterationSyntax syntax)
    {
        CheckLoopName(syntax.Name);
        var span = syntax.Span;
        int id = _nextLoop++;
        int scope = _nextScope++;
        List<HirStatement> setup = [], advance = [];
        HirRead Capture(string role, HirExpr expr, SyntaxToken? name = null)
        {
            HirSymbol sym;
            if (name == null) sym = PrivateSlot(role, expr.Type, expr.Span);
            else
            {
                CheckLoopName(name);
                if (SameName(name, syntax.Name)) throw Duplicate(name, syntax.Name!.Span);
                sym = new(_symbols.Count, name.Text, false, null, name.Span, expr.Type, BindingKind.Let, scope);
                _symbols.Add(sym);
            }
            setup.Add(new HirDeclare(sym, expr.Span));
            setup.Add(new HirAssignment(sym, expr, expr.Span) { FlowRole = "capture-" + role });
            return new(sym, name?.Span ?? expr.Span);
        }
        HirExpr Op(string op, HirExpr a, HirExpr b) => BindBinary(op, new Operand(a), new Operand(b), span, span);
        HirLiteral Number(Int128 n, HirType type) => new(n, span, type);
        HirExpr Cast(HirExpr value, HirType type) => ConvertTo(value, type, span);

        HirExpr guard;
        HirRead? index = null;
        Int128? trips = null;
        var start = BindExpression(syntax.Start);
        if (syntax.End == null)
        {
            var n = TripOperand(Materialize(start), false);
            var count = Capture("count", n);
            if (n is HirLiteral literal) trips = literal.Value;
            if (syntax.Index != null) index = Capture("index", Number(0, n.Type), syntax.Index);
            guard = Op(">", count, Number(0, n.Type));
            if (trips == null)
            {
                advance.Add(new HirTransfer(id, false, Op("==", count, Number(1, n.Type)), span));
                advance.Add(new HirAssignment(count.Symbol, Cast(Op("-", count, Number(1, n.Type)), n.Type), span));
            }
            if (index != null) advance.Add(new HirAssignment(index.Symbol, Cast(Op("+", index, Number(1, n.Type)), n.Type), span));
        }
        else
        {
            var ends = Join([start, BindExpression(syntax.End)], span);
            RequireInteger(ends[0]);
            var stepValue = syntax.Step == null ? Number(1, HirType.Int16) : TripOperand(Materialize(BindExpression(syntax.Step)), true);
            index = Capture("index", ends[0], syntax.Index);
            var end = Capture("end", ends[1]);
            var step = Capture("step", stepValue);
            if (stepValue is not HirLiteral)
            {
                var invalid = new HirExit(MainExit.InvalidRangeStep, Op("==", step, Number(0, step.Type)), syntax.Step!.Span);
                setup.Add(invalid);
            }
            var up = Op(">", step, Number(0, step.Type));
            HirExpr Choose(HirExpr yes, HirExpr no) => new HirChoice([up], [yes, no], yes.Type, span);
            guard = Choose(Op("<=", index, end), Op(">=", index, end));
            if (KnownEndpoint(ends[0]) is { } lo && KnownEndpoint(ends[1]) is { } hi && stepValue is HirLiteral s)
            {
                trips = (s.Value > 0 ? lo <= hi : lo >= hi) ? 1 + Int128.Abs(hi - lo) / Int128.Abs(s.Value) : 0;
            }
            var u = Unsigned(index.Type);
            HirExpr Rank(HirExpr v) => index.Type.IsSigned()
                ? Op("^", Cast(v, u), Number(Int128.One << (8 * u.ByteWidth() - 1), u)) : Cast(v, u);
            if (trips == null)
            {
                var stepBits = Cast(step, Unsigned(step.Type));
                var magnitude = Choose(stepBits, new HirUnary("-", stepBits, span, span));
                var distance = Choose(Op("-", Rank(end), Rank(index)), Op("-", Rank(index), Rank(end)));
                advance.Add(new HirTransfer(id, false, Op(">", magnitude, distance), span));
            }
            // After the distance check (or a proved remaining constant trip),
            // this low-W sum represents the mathematical next index in T.
            advance.Add(new HirAssignment(index.Symbol, Cast(Op("+", Cast(index, u), Cast(step, u)), index.Type), span));
        }
        _loops.Push((id, syntax.Name));
        if (syntax.Index != null) _names.Add(syntax.Index.Text, index!.Symbol);
        var body = BindBlock(syntax.Body.Statements, syntax.Body.Span);
        if (syntax.Index != null) _names.Remove(syntax.Index.Text);
        _loops.Pop();
        HirSymbol? counter = null;
        if (trips is { } bound)
        {
            var max = Int128.Max(0, bound - 1);
            counter = PrivateSlot("remaining", max <= ushort.MaxValue ? HirType.UInt16 :
                max <= uint.MaxValue ? HirType.UInt32 : HirType.UInt64, span);
        }
        setup.Add(new HirLoop(id, LoopKind.While, guard, body, span)
        {
            Advance = new(scope, advance, span),
            Countdown = counter,
            StaticTrips = trips
        });
        return new(scope, setup, span);
    }
}
