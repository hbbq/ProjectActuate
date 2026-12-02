using System;
using System.Collections.Generic;
using System.Linq;

namespace ProjectActuate.ActScript;

internal sealed class Parser
{
    private static readonly HashSet<string> Deferred = new((
        "and as asm await bool break case checked const continue default define else enum expose false " +
        "fixed16 fixed32 fixed64 flags for function get goto halt if import in inline int8 int32 int64 " +
        "let loop match mod namespace noinline not on optional or out private public pure ref repeat " +
        "requires return saturate set sleep start static step struct task throws true try uint8 uint16 " +
        "uint32 uint64 union unsafe until volatile while xor yield").Split(' '), StringComparer.OrdinalIgnoreCase);

    private readonly string _source;
    private readonly SyntaxToken[] _allTokens;
    private readonly SyntaxToken[] _tokens;
    private int _pos;
    private SyntaxToken Current => _tokens[_pos];
    private SyntaxToken Take() => _tokens[_pos++];
    private bool Is(string text) => Current.Text.Equals(text, StringComparison.OrdinalIgnoreCase);
    private bool Separator => Is(";") || Current.Kind == TokenKind.Newline;
    private bool End => Current.Kind == TokenKind.End;

    internal Parser(string source)
    {
        _source = source;
        _allTokens = new Lexer(source).Read();
        _tokens = _allTokens.Where(t => t.Kind is not (TokenKind.Space or TokenKind.Comment or TokenKind.DocComment)).ToArray();
    }

    internal SyntaxTree Parse()
    {
        List<DeclarationSyntax> globals = [];
        List<MainSyntax> entries = [];
        SkipSeparators();
        while (!End)
        {
            if (Is("var")) globals.Add(Declaration(true));
            else if (Is("main")) entries.Add(Main());
            else
            {
                RejectDeferred();
                if (Current.Kind == TokenKind.Name)
                    throw Error("ACT-TOPLEVEL", "Executable statements are allowed only inside main.");
                throw Syntax("Expected a global declaration or main.");
            }
            if (!End && !Separator) throw Syntax("Separate top-level items with a newline or semicolon.");
            SkipSeparators();
        }
        return new(_source, _allTokens, globals, entries);
    }

    private MainSyntax Main()
    {
        SyntaxToken keyword = Take();
        Require("{", "Expected '{' on the main header line.");
        List<StatementSyntax> body = [];
        SkipSeparators();
        while (!Is("}"))
        {
            if (End) throw Syntax("Expected '}' to close main.");
            if (Is("{")) throw Unsupported("Nested blocks");
            if (Is("var"))
            {
                body.Add(Declaration(false));
            }
            else
            {
                SyntaxToken name = Identifier();
                if (!Is("="))
                {
                    if (Is("+") || Is("-")) throw Unsupported("Increment/decrement statements");
                    RejectDeferred();
                    throw Syntax("Expected '=' after the assignment target.");
                }
                Take();
                ExprSyntax value = Expression();
                body.Add(new AssignmentSyntax(name, value, name.Span.Through(value.Span)));
            }
            if (!Separator && !Is("}") && !End) throw Syntax("Expected a newline, semicolon or '}' after statement.");
            SkipSeparators();
        }
        return new(keyword, body, keyword.Span.Through(Take().Span));
    }

    private DeclarationSyntax Declaration(bool global)
    {
        SourceSpan start = Take().Span;
        SyntaxToken name = Identifier();
        SyntaxToken? type = null;
        if (Is(":"))
        {
            Take();
            if (!Is("int16"))
            {
                RejectDeferred();
                if (Current.Kind == TokenKind.Name) throw Error("ACT-NAME", $"Unknown type '{Current.Text}'.");
                throw Syntax("Expected an int16 type annotation.");
            }
            type = Take();
        }
        else if (global) throw Syntax("A global declaration requires ': int16' and a literal initializer.");

        ExprSyntax? value = null;
        if (Is("="))
        {
            Take();
            value = Expression();
        }
        else if (global || type == null) throw Syntax("Expected '=' and an initializer.");
        return new(name, type, value, start.Through(value?.Span ?? type!.Span));
    }

    // At one precedence level each pending group only needs the left operand and operator.
    // An explicit stack also handles very long expression chains and deeply nested parentheses.
    private ExprSyntax Expression()
    {
        var groups = new Stack<(SyntaxToken Open, ExprSyntax? Left, SyntaxToken? Operator)>();
        ExprSyntax? left = null;
        SyntaxToken? op = null;
        while (true)
        {
            SkipNewlines(); // after '=', a binary operator, or '('
            if (Is("("))
            {
                groups.Push((Take(), left, op));
                left = null;
                op = null;
                continue;
            }
            ExprSyntax atom = Atom(groups.Count != 0);
            while (true)
            {
                left = op == null ? atom : new BinarySyntax(left!, op, atom, left!.Span.Through(atom.Span));
                if (groups.Count != 0) SkipNewlines();
                if (Is("+") || Is("-"))
                {
                    op = Take();
                    break;
                }
                RejectDeferred();
                if (groups.Count == 0) return left;
                var close = Require(")", "Expected ')' to close the expression.");
                var outer = groups.Pop();
                atom = new GroupSyntax(left, outer.Open.Span.Through(close.Span));
                left = outer.Left;
                op = outer.Operator;
            }
        }
    }

    private ExprSyntax Atom(bool insideParentheses)
    {
        SourceSpan start = Current.Span;
        bool negative = Is("-");
        if (negative)
        {
            Take();
            if (insideParentheses) SkipNewlines();
            if (Current.Kind != TokenKind.Decimal)
            {
                if (Is("(") || Current.Kind == TokenKind.Name) throw Unsupported("Unary negation of an expression");
                RejectDeferred();
                throw Syntax("Expected decimal digits after the sign.");
            }
        }
        if (Current.Kind == TokenKind.Decimal)
        {
            SyntaxToken digits = Take();
            return new LiteralSyntax(digits, negative, start.Through(digits.Span));
        }
        if (Is("+")) throw Unsupported("Unary plus");
        return new NameSyntax(Identifier());
    }

    private SyntaxToken Identifier()
    {
        RejectDeferred();
        if (Current.Kind != TokenKind.Name) throw Syntax("Expected an identifier.");
        if (Is("main") || Is("var") || Is("int16"))
            throw Error("ACT-RESERVED", $"'{Current.Text}' is a reserved keyword.");
        return Take();
    }

    private void RejectDeferred()
    {
        if (Current.Kind == TokenKind.DeferredLiteral || Deferred.Contains(Current.Text))
            throw Unsupported($"'{Current.Text}'");
        if (Is(".") || Is("(") || Is("["))
            throw Unsupported("Member access, calls and indexing");
        if (Current.Kind == TokenKind.Punctuation &&
            Current.Text is not ("{" or "}" or ")" or "+" or "-" or "=" or ";" or ":"))
            throw Unsupported($"'{Current.Text}'");
    }

    private SyntaxToken Require(string text, string message) => Is(text) ? Take() : throw Syntax(message);
    private void SkipSeparators() { while (Separator) Take(); }
    private void SkipNewlines() { while (Current.Kind == TokenKind.Newline) Take(); }
    private ScriptError Error(string code, string message) => new(code, message, Current.Span);
    private ScriptError Syntax(string message) => Error("ACT-SYNTAX", message);
    private ScriptError Unsupported(string feature) => Error("ACT-UNSUPPORTED", $"{feature} is unsupported in milestone 0.1.");
}
