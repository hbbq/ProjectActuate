namespace ProjectActuate.ActScript;

internal sealed partial class Binder
{
    private sealed record DispatchPlan(HirExpr Subject, HirSymbol? Capture, List<IReadOnlyList<CaseInterval>> Cases,
        List<HirExpr> Guards, bool Total);

    private DispatchPlan PlanMatch(MatchSyntax match, bool required, DeclarationSyntax? declaring)
    {
        var subject = Materialize(BindExpression(match.Subject, required, declaring));
        var type = subject.Type;
        HirSymbol? capture = required ? null : PrivateSlot("subject", type, subject.Span);
        List<IReadOnlyList<CaseInterval>> cases = [];
        List<CaseInterval> all = [];
        List<HirExpr> guards = [];
        bool fallback = false;
        Int128 covered = 0;
        var domain = type.Max() - type.Min() + 1;
        Int128 Endpoint(ExprSyntax expr)
        {
            var value = Materialize(BindExpression(expr, true, declaring), type);
            if ((value.Type == HirType.Bool) != (type == HirType.Bool))
                throw new ScriptError("ACT-TYPE", "Pattern and subject must both be bool or both be integers.", expr.Span);
            var n = ConstantEvaluator.Evaluate(value);
            if (!type.Fits(n)) throw RangeError(type, expr.Span);
            return n;
        }
        foreach (var arm in match.Cases)
        {
            List<CaseInterval> intervals = [];
            HirExpr? guard = null;
            foreach (var item in arm.Patterns)
            {
                var lo = Endpoint(item.Low);
                var hi = item.High == null ? lo : Endpoint(item.High);
                if (item.High != null && type == HirType.Bool)
                    throw new ScriptError("ACT-TYPE", "Intervals require an integer subject.", item.Span);
                if (lo > hi) throw new ScriptError("ACT-MATCH-INTERVAL", "Interval is reversed.", item.Span);
                var overlap = all.Find(old => old.Low <= hi && lo <= old.High);
                if (overlap != null) throw new ScriptError("ACT-MATCH-OVERLAP", "Pattern overlaps an earlier case.", item.Span, overlap.Span);
                var interval = new CaseInterval(lo, hi, item.Span);
                intervals.Add(interval);
                all.Add(interval);
                covered += hi - lo + 1;
                if (capture == null) continue;
                HirExpr Test(string op, Int128 n) => new HirBinary(op, new HirRead(capture, item.Span),
                    new HirLiteral(n, item.Span, type), item.Span, item.Span, HirType.Bool);
                HirExpr test = lo == hi ? Test("==", lo) : new HirBinary("and", Test(">=", lo), Test("<=", hi), item.Span, item.Span, HirType.Bool);
                guard = guard == null ? test : new HirBinary("or", guard, test, item.Span, item.Span, HirType.Bool);
            }
            cases.Add(intervals);
            if (intervals.Count == 0) fallback = true;
            else if (covered < domain && guard != null) guards.Add(guard);
        }
        return new(subject, capture, cases, guards, covered == domain || fallback);
    }

    private HirBlock BindMatchStatement(MatchSyntax match)
    {
        var plan = PlanMatch(match, false, null);
        var bodies = match.Cases.Select(c => BindBlock(c.Body!.Statements, c.Body.Span)).ToArray();
        var arms = plan.Guards.Select((g, i) => new HirArm(g, bodies[i])).ToArray();
        HirBlock? otherwise = plan.Total ? bodies[arms.Length] : null;
        return new(_nextScope++, [new HirDeclare(plan.Capture!,match.Subject.Span),
            new HirAssignment(plan.Capture!,plan.Subject,match.Subject.Span) { FlowRole="match-subject" },
            new HirIf(arms,otherwise,match.Span)], match.Span);
    }

    private HirMatchValue BindMatchValue(MatchSyntax match, bool required, DeclarationSyntax? declaring)
    {
        _hasValueChoice = true;
        _straightLineAssigned = null;
        var plan = PlanMatch(match, required, declaring);
        var operands = match.Cases.Select(c => BindExpression(c.Value!, required, declaring)).ToArray();
        if (!plan.Total) throw new ScriptError("ACT-MATCH-COVERAGE", "A value match must cover its entire subject domain.", match.Subject.Span);
        var values = Join(operands, match.Span);
        var dispatch = new HirChoice(plan.Guards, values.Take(plan.Guards.Count + 1).ToArray(), values[0].Type, match.Span);
        return new(plan.Subject, plan.Capture, plan.Cases, values, dispatch, match.Span);
    }
}
