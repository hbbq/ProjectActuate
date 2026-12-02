namespace ProjectActuate.ActScript;

internal sealed partial class Binder
{
    private sealed record LabelLocation(SyntaxToken Name, int Scope, HashSet<int> Bindings);
    private readonly Dictionary<int, int> _parents = [];
    private readonly Dictionary<string, SyntaxToken> _claimedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LabelLocation> _labels = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<LabelLocation> _gotos = [];

    private LabelLocation Location(SyntaxToken name) => new(name, _scope,
        _names.Values.Where(s => !s.IsGlobal).Select(s => s.Id).ToHashSet());

    private void ResolveLabels()
    {
        foreach (var label in _labels.Values)
            if (_claimedNames.TryGetValue(label.Name.Text, out var collision))
                throw label.Name.Span.Start > collision.Span.Start ? Duplicate(label.Name, collision.Span) : Duplicate(collision, label.Name.Span);
        foreach (var jump in _gotos)
        {
            if (!_labels.TryGetValue(jump.Name.Text, out var dest))
                throw new ScriptError("ACT-GOTO-TARGET", "Expected a label declared within main.", jump.Name.Span);
            int scope = jump.Scope;
            while (scope != dest.Scope && scope >= 0) scope = _parents[scope];
            if (scope < 0) throw new ScriptError("ACT-GOTO-SCOPE", "Goto cannot enter a nested or sibling block.", jump.Name.Span, dest.Name.Span);
            HashSet<int> retained = [];
            while (scope >= 0) { retained.Add(scope); scope = _parents[scope]; }
            var changed = new HashSet<int>(dest.Bindings);
            changed.SymmetricExceptWith(jump.Bindings);
            var barrier = changed.Order().Select(id => _symbols[id]).FirstOrDefault(sym => retained.Contains(sym.ScopeId));
            if (barrier != null) throw new ScriptError("ACT-GOTO-BARRIER", "Goto crosses a declaration in a retained scope.", jump.Name.Span, barrier.Span);
        }
    }
}
