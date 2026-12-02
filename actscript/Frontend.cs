using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

public static class Frontend
{
    public static SyntaxTree Parse(string source) => new Parser(source).Parse();
    public static HirProgram Bind(string source) => Bind(Parse(source));
    public static HirProgram Bind(SyntaxTree tree) => new Binder().Bind(tree);
}

internal sealed partial class Binder
{
    private readonly Dictionary<string, DeclarationSyntax> _globals = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HirSymbol> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<HirSymbol> _symbols = [];
    private readonly List<HirAssignment> _assignments = [];
    private readonly HashSet<int> _assigned = [];

    internal HirProgram Bind(SyntaxTree tree)
    {
        if (tree.Entries.Count == 0)
            throw new ScriptError("ACT-MAIN-COUNT", "A program requires a main block.", tree.Tokens[^1].Span);
        var main = tree.Entries[0];
        if (tree.Entries.Count > 1)
            throw new ScriptError("ACT-MAIN-COUNT", "A program has exactly one main block.",
                tree.Entries[1].Keyword.Span, main.Keyword.Span);

        foreach (var global in tree.Globals)
        {
            if (!_globals.TryAdd(global.Name.Text, global))
                throw Duplicate(global.Name, _globals[global.Name.Text].Name.Span);
        }
        foreach (var global in tree.Globals) Declare(global, true);

        foreach (var statement in main.Body)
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
                default:
                    throw new InvalidOperationException("Unknown statement in the syntax tree.");
            }
        }
        return new(_symbols.AsReadOnly(), _assignments.AsReadOnly(), main.Span);
    }

    private void Declare(DeclarationSyntax declaration, bool global)
    {
        var name = declaration.Name;
        if (_names.TryGetValue(name.Text, out var previous)) throw Duplicate(name, previous.Span);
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

        var symbol = new HirSymbol(_symbols.Count, name.Text, global, imageOrConstValue, name.Span, type!.Value, kind);
        _names.Add(name.Text, symbol);
        _symbols.Add(symbol);
        if (imageOrConstValue.HasValue) _assigned.Add(symbol.Id);
        if (runtimeValue != null) Store(symbol, runtimeValue, declaration.Span);
    }

    private void Store(HirSymbol symbol, HirExpr value, SourceSpan span)
    {
        _assignments.Add(new(symbol, value, span));
        _assigned.Add(symbol.Id);
    }

    private void Update(UpdateSyntax update)
    {
        var target = MutableTarget(update.Name);
        EnsureAssigned(target, update.Name.Span);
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

    private void EnsureAssigned(HirSymbol symbol, SourceSpan span)
    {
        if (!_assigned.Contains(symbol.Id))
            throw new ScriptError("ACT-UNASSIGNED", $"'{symbol.Name}' is read before assignment.", span, symbol.Span);
    }

    private static ScriptError Duplicate(SyntaxToken name, SourceSpan previous) =>
        new("ACT-SHADOW", $"'{name.Text}' is already declared.", name.Span, previous);

    private static ScriptError Unknown(SyntaxToken name) =>
        new("ACT-NAME", $"Unknown name '{name.Text}'.", name.Span);
}
