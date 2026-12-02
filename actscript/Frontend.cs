using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

public static class Frontend
{
    public static SyntaxTree Parse(string source) => new Parser(source).Parse();
    public static HirProgram Bind(string source) => Bind(Parse(source));
    public static HirProgram Bind(SyntaxTree tree) => Analyze(tree).Program;

    internal static (HirProgram Program, MirGraph Graph) Analyze(SyntaxTree tree)
    {
        var program = new Binder().Bind(tree);
        var graph = MirGraph.Create(MirLowering.Lower(program), program.HasSourceFlow);
        if (program.InferenceErrors.Count>0)
        {
            var error=program.InferenceErrors[0];
            bool live=graph.Blocks.Values.Where(b=>graph.Reachable.Contains(b.Id))
                .Any(b=>graph.Instructions.Skip(b.Start).Take(b.End-b.Start).OfType<MirUninferred>().Any(i=>i.Error==error));
            throw new ScriptError(live ? "ACT-UNASSIGNED" : "ACT-TYPE",live ? $"'{error.Name}' is read before assignment." :
                $"Cannot infer '{error.Name}' from its own initializer.",error.Span,error.Declaration);
        }
        graph.CheckAssignment(program.Symbols);
        return (program, graph);
    }
}

internal sealed partial class Binder
{
    private readonly Dictionary<string, DeclarationSyntax> _globals = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HirSymbol> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<HirSymbol> _symbols = [];
    private readonly List<HirAssignment> _assignments = [];
    private List<HirStatement> _statements = [];
    private int _nextScope;
    private int _scope = -1;
    private bool _hasValueChoice;
    private readonly Stack<(int Id, SyntaxToken? Name)> _loops = new();
    private int _nextLoop;
    private readonly List<HirUninferred> _inferenceErrors=[];
    // The accepted straight-line frontend diagnosed a bad read before binding
    // any later operands or statements. Preserve that first-error ordering.
    private HashSet<int>? _straightLineAssigned;

    internal HirProgram Bind(SyntaxTree tree)
    {
        if (tree.Entries.Count == 0)
            throw new ScriptError("ACT-MAIN-COUNT", "A program requires a main block.", tree.Tokens[^1].Span);
        var main = tree.Entries[0];
        if (tree.Entries.Count > 1)
            throw new ScriptError("ACT-MAIN-COUNT", "A program has exactly one main block.",
                tree.Entries[1].Keyword.Span, main.Keyword.Span);

        if (!main.Body.Any(s => s is BlockSyntax or IfSyntax or ExitSyntax or LoopSyntax or TransferSyntax or IterationSyntax or MatchStatementSyntax or GotoSyntax or LabelSyntax))
            _straightLineAssigned = [];
        foreach (var global in tree.Globals)
        {
            if (!_globals.TryAdd(global.Name.Text, global))
                throw Duplicate(global.Name, _globals[global.Name.Text].Name.Span);
        }
        foreach (var global in tree.Globals) Declare(global, true);

        var body = BindBlock(main.Body, main.Span);
        ResolveLabels();
        var close = tree.Tokens.First(t => t.Span.Start == main.Span.Start + main.Span.Length - 1);
        return new(_symbols.AsReadOnly(), _assignments.AsReadOnly(), main.Span, body, close.Span) { InferenceErrors=_inferenceErrors, HasLabels = _labels.Count != 0, HasValueChoice = _hasValueChoice };
    }

    private HirBlock BindBlock(IReadOnlyList<StatementSyntax> statements, SourceSpan span)
    {
        var parent = _statements;
        _statements = [];
        int parentScope = _scope;
        _scope = _nextScope++;
        _parents.Add(_scope,parentScope);
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case DeclarationSyntax declaration:
                    Declare(declaration, false);
                    break;
                case AssignmentSyntax assignment:
                    var target = MutableTarget(assignment.Name);
                    var value = BindExpression(assignment.Value);
                    Store(target, Implicit(value, target.Type), assignment.Span);
                    break;
                case UpdateSyntax update:
                    Update(update);
                    break;
                case BlockSyntax block:
                    _statements.Add(BindBlock(block.Statements, block.Span));
                    break;
                case IfSyntax branch:
                    List<HirArm> arms = [];
                    foreach (var arm in branch.Arms)
                        arms.Add(new(Condition(arm.Condition), BindBlock(arm.Body.Statements, arm.Body.Span)));
                    var otherwise = branch.Otherwise is { } alternative
                        ? BindBlock(alternative.Statements, alternative.Span) : null;
                    _statements.Add(new HirIf(arms, otherwise, branch.Span));
                    break;
                case LabelSyntax label:
                    if (!_labels.TryAdd(label.Name.Text,Location(label.Name)))
                        throw Duplicate(label.Name,_labels[label.Name.Text].Name.Span);
                    _statements.Add(new HirLabel(label.Name.Text,label.Span));
                    break;
                case GotoSyntax jump:
                    _gotos.Add(Location(jump.Name));
                    _statements.Add(new HirGoto(jump.Name.Text,jump.Guard==null ? null : Condition(jump.Guard),jump.Span));
                    break;
                case MatchStatementSyntax match:
                    _statements.Add(BindMatchStatement(match.Match));
                    break;
                case IterationSyntax iteration:
                    _statements.Add(BindIteration(iteration));
                    break;
                case LoopSyntax loop:
                    CheckLoopName(loop.Name);
                    var loopId = _nextLoop++;
                    var test = loop.Kind == LoopKind.While ? Condition(loop.Condition!) : null;
                    _loops.Push((loopId, loop.Name));
                    var loopBody = BindBlock(loop.Body.Statements, loop.Body.Span);
                    _loops.Pop();
                    if (loop.Kind == LoopKind.Until) test = Condition(loop.Condition!);
                    _statements.Add(new HirLoop(loopId, loop.Kind, test, loopBody, loop.Span));
                    break;
                case TransferSyntax transfer:
                    var enclosing = _loops.Where(l => transfer.Name == null || SameName(transfer.Name, l.Name)).ToArray();
                    if (enclosing.Length == 0) throw new ScriptError("ACT-LOOP-TARGET", "Expected an enclosing loop.", transfer.Name?.Span ?? transfer.Span);
                    _statements.Add(new HirTransfer(enclosing[0].Id, transfer.Continue,
                        transfer.Guard == null ? null : Condition(transfer.Guard), transfer.Span));
                    break;
                case ExitSyntax exit:
                    var kind = exit.Keyword.Text.Equals("halt", StringComparison.OrdinalIgnoreCase) ? MainExit.Halt : MainExit.Return;
                    _statements.Add(new HirExit(kind, exit.Guard is null ? null : Condition(exit.Guard), exit.Keyword.Span));
                    break;
                default:
                    throw new InvalidOperationException("Unknown statement in the syntax tree.");
            }
        }
        var result = new HirBlock(_scope, _statements.AsReadOnly(), span);
        foreach (var declaration in _statements.OfType<HirDeclare>())
            _names.Remove(declaration.Symbol.Name);
        _statements = parent;
        _scope = parentScope;
        return result;
    }

    private static bool SameName(SyntaxToken name, SyntaxToken? other) =>
        name.Text.Equals(other?.Text, StringComparison.OrdinalIgnoreCase);

    private void CheckLoopName(SyntaxToken? name)
    {
        if (name == null) return;
        _claimedNames.TryAdd(name.Text,name);
        if (_names.TryGetValue(name.Text, out var existing)) throw Duplicate(name, existing.Span);
        foreach (var loop in _loops)
            if (SameName(name, loop.Name)) throw Duplicate(name, loop.Name!.Span);
    }

    private HirExpr Condition(ExprSyntax condition)
    {
        var value = Materialize(BindExpression(condition));
        if (value.Type != HirType.Bool)
            throw new ScriptError("ACT-TYPE", "A condition requires bool.", condition.Span);
        return value;
    }

    private void Declare(DeclarationSyntax declaration, bool global)
    {
        var name = declaration.Name;
        CheckLoopName(name);
        BindingKind kind = declaration.Keyword.Text.ToLowerInvariant() switch
        {
            "var" => BindingKind.Var,
            "let" => BindingKind.Let,
            "const" => BindingKind.Const,
            _ => throw new InvalidOperationException("Unknown declaration kind.")
        };
        HirType? type = declaration.TypeName is { } annotation ? HirTypes.FromName(annotation) : null;
        if (global && kind != BindingKind.Const && type is null)
            throw new ScriptError("ACT-TYPE", "A stored global requires an explicit type.", name.Span);

        // Bind an explicitly typed ordinary local before its initializer. The
        // declaration event kills its assignment fact before evaluating the RHS.
        if (!global && kind != BindingKind.Const && type is { } localType)
        {
            var local = Install(localType, null);
            if (declaration.Initializer is { } value)
                Store(local, Implicit(BindExpression(value), localType), declaration.Span);
            return;
        }

        HirExpr? runtimeValue = null;
        Int128? imageOrConstValue = null;
        if (declaration.Initializer is { } initializer)
        {
            bool required = global || kind == BindingKind.Const;
            var bound = BindExpression(initializer, required, declaration);
            if (required)
            {
                var expr = Materialize(bound, type);
                if (type is { } destination && expr.Type != destination)
                {
                    RequireIntegerConversion(expr, destination);
                    // The initializer's final exact value may adapt even when its whole type cannot.
                    expr = new HirConvert(expr, destination, initializer.Span, RequireFit: true);
                }
                imageOrConstValue = ConstantEvaluator.Evaluate(expr);
                type = expr.Type;
            }
            else
            {
                runtimeValue = type.HasValue ? Implicit(bound, type.Value) : Materialize(bound);
                type = runtimeValue.Type;
            }
        }
        else if (global || kind != BindingKind.Var || type is null)
            throw new ScriptError("ACT-SYNTAX", "This declaration requires an initializer.", name.Span);

        var symbol = Install(type!.Value, imageOrConstValue);
        if (runtimeValue != null) Store(symbol, runtimeValue, declaration.Span);

        HirSymbol Install(HirType storageType, Int128? initial)
        {
            var binding = new HirSymbol(_symbols.Count, name.Text, global, initial, name.Span, storageType, kind, _scope);
            _names.Add(name.Text, binding);
            _symbols.Add(binding);
            if (initial.HasValue) _straightLineAssigned?.Add(binding.Id);
            if (!global) _statements.Add(new HirDeclare(binding, declaration.Span));
            return binding;
        }
    }

    private void Store(HirSymbol symbol, HirExpr value, SourceSpan span)
    {
        var assignment = new HirAssignment(symbol, value, span);
        _assignments.Add(assignment);
        _statements.Add(assignment);
        _straightLineAssigned?.Add(symbol.Id);
    }

    private void Update(UpdateSyntax update)
    {
        var target = MutableTarget(update.Name);
        CheckStraightLineRead(target, update.Name.Span);
        var read = new HirRead(target, update.Name.Span);
        RequireInteger(read);
        string spelling = update.Operator.Text.ToLowerInvariant();
        string op = spelling switch
        {
            "++" => "+",
            "--" => "-",
            "+=" or "-=" or "*=" or "/=" or "mod=" or "&=" or "|=" or "^=" or "<<=" or ">>=" => spelling[..^1],
            _ => throw UnsupportedOperator(spelling, update.Operator.Span)
        };
        var rhs = update.Value is { } expression ? BindExpression(expression) : new Operand(1, update.Operator.Span);
        if (op is "+" or "-" or "*" or "/" or "mod")
            rhs = new Operand(Implicit(rhs, target.Type));
        var result = BindBinary(op, new Operand(read), rhs, update.Span, update.Operator.Span);
        Store(target, ConvertTo(result, target.Type, update.Span), update.Span);
    }

    private HirSymbol MutableTarget(SyntaxToken name)
    {
        if (!_names.TryGetValue(name.Text, out var symbol)) throw Unknown(name);
        if (symbol.Kind != BindingKind.Var)
            throw new ScriptError("ACT-IMMUTABLE", $"'{symbol.Name}' is immutable.", name.Span, symbol.Span);
        return symbol;
    }

    private static ScriptError Duplicate(SyntaxToken name, SourceSpan previous) =>
        new("ACT-SHADOW", $"'{name.Text}' is already declared.", name.Span, previous);

    private static ScriptError Unknown(SyntaxToken name) =>
        new("ACT-NAME", $"Unknown name '{name.Text}'.", name.Span);

    private void CheckStraightLineRead(HirSymbol symbol, SourceSpan span)
    {
        if (_straightLineAssigned is not null && !_straightLineAssigned.Contains(symbol.Id))
            throw Unassigned(symbol, span);
    }

    internal static ScriptError Unassigned(HirSymbol symbol, SourceSpan span) =>
        new("ACT-UNASSIGNED", $"'{symbol.Name}' is read before assignment.", span, symbol.Span);
}
