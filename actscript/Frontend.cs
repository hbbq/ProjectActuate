using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ProjectActuate.ActScript;

public static class Frontend
{
    public static SyntaxTree Parse(string source) => new Parser(source).Parse();
    public static HirProgram Bind(string source) => Bind(Parse(source));
    public static HirProgram Bind(SyntaxTree tree) => new Binder().Bind(tree);
}

internal sealed class Binder
{
    private readonly Dictionary<string, HirSymbol> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<HirSymbol> _symbols = [];
    private readonly List<HirAssignment> _assignments = [];
    private readonly HashSet<int> _assigned = [];

    internal HirProgram Bind(SyntaxTree tree)
    {
        if (tree.Entries.Count == 0)
        {
            throw new ScriptError("ACT-MAIN-COUNT", "A program requires a main block.", tree.Tokens[^1].Span);
        }
        var main = tree.Entries[0];
        if (tree.Entries.Count > 1)
        {
            throw new ScriptError("ACT-MAIN-COUNT", "A program has exactly one main block.",
                tree.Entries[1].Keyword.Span, main.Keyword.Span);
        }

        var globalNames = tree.Globals.Select(decl => decl.Name.Text).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var global in tree.Globals)
        {
            var initializer = global.Initializer!;
            if (initializer is not LiteralSyntax literal) RejectGlobalExpression(initializer, globalNames);
            else Declare(global, true, ReadLiteral(literal, true));
        }

        foreach (var statement in main.Body)
        {
            if (statement is DeclarationSyntax declaration)
            {
                var target = Declare(declaration, false, null);
                if (declaration.Initializer != null)
                {
                    Assign(target, declaration.Initializer, declaration.TypeName != null, declaration.Span);
                }
            }
            else if (statement is AssignmentSyntax assignment)
            {
                Assign(Resolve(assignment.Name), assignment.Value, true, assignment.Span);
            }
        }
        return new(_symbols.ToArray(), _assignments.ToArray(), main.Span);
    }

    private HirSymbol Declare(DeclarationSyntax declaration, bool global, short? initialValue)
    {
        var name = declaration.Name;
        if (_names.TryGetValue(name.Text, out var previous))
        {
            throw new ScriptError("ACT-SHADOW", $"'{name.Text}' is already declared.", name.Span, previous.Span);
        }
        var symbol = new HirSymbol(_symbols.Count, name.Text, global, initialValue, name.Span);
        _names.Add(name.Text, symbol);
        _symbols.Add(symbol);
        if (global) _assigned.Add(symbol.Id);
        return symbol;
    }

    private HirSymbol Resolve(SyntaxToken name) => _names.TryGetValue(name.Text, out var symbol) ? symbol :
        throw new ScriptError("ACT-NAME", $"Unknown name '{name.Text}'.", name.Span);

    private static void RejectGlobalExpression(ExprSyntax expr, HashSet<string> globals)
    {
        // Check for runtime dependencies before classifying a literal-only expression as deferred.
        var pending = new Stack<ExprSyntax>();
        pending.Push(expr);
        while (pending.TryPop(out var part))
        {
            switch (part)
            {
                case NameSyntax name:
                    if (!globals.Contains(name.Name.Text))
                        throw new ScriptError("ACT-NAME", $"Unknown name '{name.Name.Text}'.", name.Span);
                    throw new ScriptError("ACT-NONCONST-INIT", "A global initializer cannot read a mutable global.", name.Span);
                case GroupSyntax group:
                    pending.Push(group.Inner);
                    break;
                case BinarySyntax binary:
                    pending.Push(binary.Right);
                    pending.Push(binary.Left);
                    break;
            }
        }
        throw new ScriptError("ACT-UNSUPPORTED", "Only signed decimal literals can initialize globals in milestone 0.1.", expr.Span);
    }

    private void Assign(HirSymbol target, ExprSyntax expr, bool annotated, SourceSpan span)
    {
        var pending = new Stack<(ExprSyntax Expr, bool Visited, bool Int16Context)>();
        var values = new Stack<HirExpr>();
        pending.Push((expr, false, annotated));
        while (pending.TryPop(out var next))
        {
            switch (next.Expr)
            {
                case NameSyntax name:
                    var symbol = Resolve(name.Name);
                    if (!_assigned.Contains(symbol.Id))
                        throw new ScriptError("ACT-UNASSIGNED", $"'{symbol.Name}' is read before assignment.", name.Span, symbol.Span);
                    values.Push(new HirRead(symbol, name.Span));
                    break;
                case LiteralSyntax literal:
                    values.Push(new HirLiteral(ReadLiteral(literal, next.Int16Context), literal.Span));
                    break;
                case GroupSyntax group:
                    pending.Push((group.Inner, false, next.Int16Context));
                    break;
                case BinarySyntax binary when !next.Visited:
                    pending.Push((binary, true, false));
                    pending.Push((binary.Right, false, false));
                    pending.Push((binary.Left, false, false));
                    break;
                case BinarySyntax binary:
                    var right = values.Pop();
                    var left = values.Pop();
                    values.Push(new HirBinary(binary.Operator.Text[0], left, right, binary.Span, binary.Operator.Span));
                    break;
                default:
                    throw new InvalidOperationException("Unknown expression in the syntax tree.");
            }
        }
        _assignments.Add(new(target, values.Pop(), span));
        _assigned.Add(target.Id);
    }

    private static short ReadLiteral(LiteralSyntax literal, bool int16Context)
    {
        string text = literal.Negative ? "-" + literal.Digits.Text : literal.Digits.Text;
        bool fits = long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value);
        if (fits && value is >= short.MinValue and <= short.MaxValue) return (short)value;
        if (int16Context)
            throw new ScriptError("ACT-CONST-RANGE", "The literal is outside the int16 range -32768 through 32767.", literal.Span);
        if (!fits)
            throw new ScriptError("ACT-CONST-RANGE", "The literal exceeds the largest inferred signed integer type.", literal.Span);
        string type = value is >= int.MinValue and <= int.MaxValue ? "int32" : "int64";
        throw new ScriptError("ACT-UNSUPPORTED", $"The inferred {type} operand is unsupported in milestone 0.1.", literal.Span);
    }
}
