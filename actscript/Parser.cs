using System;
using System.Collections.Generic;
using System.Linq;

namespace ProjectActuate.ActScript;

internal sealed class Parser
{
    private static readonly HashSet<string> ScalarTypes = new(
        ["int8", "uint8", "int16", "uint16", "int32", "uint32", "int64", "uint64", "bool"],
        StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Deferred = new((
        "asm await checked define enum expose " +
        "fixed16 fixed32 fixed64 flags function get import inline " +
        "namespace noinline on optional out private public pure ref " +
        "requires saturate set sleep start static struct task throws try " +
        "union unsafe volatile yield").Split(' '), StringComparer.OrdinalIgnoreCase);

    private readonly string _source;
    private readonly SyntaxToken[] _allTokens;
    private readonly SyntaxToken[] _tokens;
    private int _pos;
    private int _blockDepth;
    private SyntaxToken Current => _tokens[_pos];
    private SyntaxToken Take() => _tokens[_pos++];
    private bool Is(string text) => Current.Text.Equals(text, StringComparison.OrdinalIgnoreCase);
    private bool DeclarationStart => Is("var") || Is("let") || Is("const");
    private bool Number => Current.Kind is TokenKind.Decimal or TokenKind.BasedInteger;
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
            if (DeclarationStart) globals.Add(Declaration(true));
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
        var block = Block();
        return new(keyword, block.Statements, keyword.Span.Through(block.Span));
    }

    private BlockSyntax Block()
    {
        var open = Require("{", "Expected '{' on the block header line.");
        if (++_blockDepth > 128)
            throw new ScriptError("ACT-SYNTAX-LIMIT", "Block nesting exceeds the compiler limit of 128.", open.Span);
        List<StatementSyntax> body = [];
        SkipSeparators();
        while (!Is("}"))
        {
            if (End) throw Syntax("Expected '}' to close the block.");
            if (Is("{")) body.Add(Block());
            else if (IsLoop) body.Add(Loop(null));
            else if (Is("break") || Is("continue")) body.Add(Transfer());
            else if (Current.Kind == TokenKind.Name && _tokens[_pos + 1].Text == ":")
            {
                var name = Identifier();
                Take();
                body.Add(IsLoop ? Loop(name) : new LabelSyntax(name));
            }
            else if (Is("goto"))
            {
                Take();
                var target = Identifier();
                body.Add(new GotoSyntax(target,Guard()));
            }
            else if (Is("match")) body.Add(new MatchStatementSyntax(Match(false)));
            else if (Is("if")) body.Add(Conditional());
            else if (Is("halt") || Is("return")) body.Add(Exit());
            else if (Is("else")) throw Syntax("An else must follow an if arm without a semicolon.");
            else body.Add(DeclarationStart ? Declaration(false) : Assignment());
            if (!Separator && !Is("}") && !End) throw Syntax("Expected a newline, semicolon or '}' after statement.");
            SkipSeparators();
        }
        _blockDepth--;
        return new(body, open.Span.Through(Take().Span));
    }

    private IfSyntax Conditional()
    {
        var start = Current.Span;
        List<IfArmSyntax> arms = [];
        BlockSyntax? otherwise = null;
        do
        {
            Take(); // if
            var condition = Expression();
            arms.Add(new(condition, Block()));
            int boundary = _pos;
            SkipNewlines();
            if (!Is("else"))
            {
                _pos = boundary;
                break;
            }
            Take();
            if (!Is("if")) otherwise = Block();
        } while (otherwise is null);
        return new(arms, otherwise, start.Through((otherwise ?? arms[^1].Body).Span));
    }

    private ExprSyntax ValueArm()
    {
        Require("{", "Expected a braced value arm.");
        var value = Expression();
        SkipNewlines();
        Require("}", "Expected one expression in the value arm.");
        return value;
    }

    private MatchSyntax Match(bool value)
    {
        var keyword = Take();
        if (++_blockDepth > 128) throw new ScriptError("ACT-SYNTAX-LIMIT","Match nesting limit exceeded.",keyword.Span);
        var subject = Expression();
        Require("{","Expected a match body.");
        SkipSeparators();
        List<CaseSyntax> cases = [];
        SyntaxToken? fallback = null;
        while (!Is("}"))
        {
            if (!Is("case") && !Is("default")) throw Syntax("Expected case, default or closing brace.");
            var arm = Take();
            if (fallback != null) throw new ScriptError("ACT-MATCH-DEFAULT","Default must be unique and final.",arm.Span,fallback.Span);
            List<PatternSyntax> patterns = [];
            if (arm.Text.Equals("default",StringComparison.OrdinalIgnoreCase)) fallback = arm;
            else while (true)
            {
                var low = Expression();
                ExprSyntax? high = null;
                if (Is("..")) { Take(); high = Expression(); }
                patterns.Add(new(low,high,low.Span.Through((high ?? low).Span)));
                if (!Is(",")) break;
                Take();
            }
            cases.Add(value ? new(arm,patterns,null,ValueArm()) : new(arm,patterns,Block(),null));
            SkipSeparators();
        }
        _blockDepth--;
        return new(subject,cases,keyword.Span.Through(Take().Span));
    }

    private ExprSyntax ValueIf()
    {
        var start = Current.Span;
        if (++_blockDepth > 128) throw Error("ACT-SYNTAX-LIMIT", "Conditional nesting limit exceeded.");
        List<ExprSyntax> conditions = [], values = [];
        do
        {
            Take();
            conditions.Add(Expression());
            values.Add(ValueArm());
            SkipNewlines();
            Require("else", "A value conditional requires else.");
        } while (Is("if"));
        values.Add(ValueArm());
        _blockDepth--;
        return new ValueIfSyntax(conditions, values, start.Through(_tokens[_pos - 1].Span));
    }

    private bool IsLoop => Is("loop") || Is("while") || Is("repeat") || Is("for");
    private StatementSyntax Loop(SyntaxToken? name)
    {
        var keyword = Take();
        if (keyword.Text.Equals("for", StringComparison.OrdinalIgnoreCase))
        {
            var index = Identifier();
            Require("in", "Expected in before the range.");
            var start = Expression();
            Require("..", "Expected inclusive range.");
            var end = Expression();
            ExprSyntax? step = null;
            if (Is("step")) { Take(); step = Expression(); }
            return new IterationSyntax(name, index, start, end, step, Block(), keyword.Span);
        }
        LoopKind kind = keyword.Text.ToLowerInvariant() switch
        {
            "while" => LoopKind.While, "loop" => LoopKind.Forever, _ => LoopKind.Until
        };
        if (kind == LoopKind.Until && !Is("{"))
        {
            var count = Expression();
            SyntaxToken? index = null;
            if (Is("as")) { Take(); index = Identifier(); }
            return new IterationSyntax(name, index, count, null, null, Block(), keyword.Span);
        }
        var condition = kind == LoopKind.While ? Expression() : null;
        var body = Block();
        if (kind == LoopKind.Until)
        {
            SkipNewlines();
            Require("until", "Expected until after the repeat body.");
            condition = Expression();
        }
        return new LoopSyntax(kind, name, condition, body, keyword.Span);
    }

    private TransferSyntax Transfer()
    {
        bool again = Is("continue");
        var keyword = Take();
        var name = Current.Kind == TokenKind.Name && !Is("if") ? Identifier() : null;
        return new(again, name, Guard(), keyword.Span);
    }

    private ExprSyntax? Guard()
    {
        if (!Is("if")) return null;
        Take();
        return Expression();
    }

    private ExitSyntax Exit()
    {
        var keyword = Take();
        ExprSyntax? guard = null;
        if (Is("if"))
        {
            Take();
            guard = Expression();
        }
        return new(keyword, guard, keyword.Span.Through(guard?.Span ?? keyword.Span));
    }

    private StatementSyntax Assignment()
    {
        SyntaxToken name = Identifier();
        if (Is("="))
        {
            Take();
            ExprSyntax value = Expression();
            return new AssignmentSyntax(name, value, name.Span.Through(value.Span));
        }
        if (Current.Text.ToLowerInvariant() is "+=" or "-=" or "*=" or "/=" or "mod=" or "&=" or "|=" or "^=" or "<<=" or ">>=")
        {
            var op = Take();
            var value = Expression();
            return new UpdateSyntax(name, op, value, name.Span.Through(value.Span));
        }
        // Keep signs separate in expressions. Only a statement target can consume a postfix pair.
        if (Is("+") || Is("-"))
        {
            var first = Take();
            if (Is(first.Text) && Current.Span.Start == first.Span.Start + first.Span.Length)
            {
                var suffix = first with { Text = first.Text + first.Text, Span = first.Span.Through(Take().Span) };
                if (!Separator && !End && !Is("}")) throw Syntax("A postfix update is a complete statement.");
                return new UpdateSyntax(name, suffix, null, name.Span.Through(suffix.Span));
            }
        }
        RejectDeferred();
        throw Syntax("Expected assignment or a standalone postfix update after the target.");
    }

    private DeclarationSyntax Declaration(bool global)
    {
        SyntaxToken keyword = Take();
        bool isVar = keyword.Text.Equals("var", StringComparison.OrdinalIgnoreCase);
        bool isConst = keyword.Text.Equals("const", StringComparison.OrdinalIgnoreCase);
        SyntaxToken name = Identifier();
        SyntaxToken? type = null;
        if (Is(":"))
        {
            Take();
            if (!ScalarTypes.Contains(Current.Text))
            {
                RejectDeferred();
                if (Current.Kind == TokenKind.Name) throw Error("ACT-NAME", $"Unknown type '{Current.Text}'.");
                throw Syntax("Expected a scalar type annotation.");
            }
            type = Take();
        }
        else if (global && !isConst) throw Syntax("A stored global requires an explicit type and initializer.");

        ExprSyntax? value = null;
        if (Is("="))
        {
            Take();
            value = Expression();
        }
        else if (global || type == null || !isVar) throw Syntax("Expected '=' and an initializer.");
        return new(name, type, value, keyword.Span.Through(value?.Span ?? type!.Span), keyword);
    }

    private enum Form { Prefix, Infix, Group, Cast }
    private readonly record struct Pending(Form Form, SyntaxToken Token, int Precedence = 0);

    // Higher numbers bind more tightly. Prefix not sits between equality and and.
    private static int InfixPrecedence(string spelling) => spelling.ToLowerInvariant() switch
    {
        "or" => 1, "xor" => 2, "and" => 3,
        "==" or "!=" => 5, "<" or "<=" or ">" or ">=" => 6,
        "|" => 7, "^" => 8, "&" => 9,
        "<<" or ">>" => 10, "+" or "-" => 11, "*" or "/" or "mod" => 12,
        _ => 0
    };

    private static void Reduce(Pending op, Stack<ExprSyntax> values)
    {
        var right = values.Pop();
        if (op.Form == Form.Prefix)
            values.Push(new UnarySyntax(op.Token, right, op.Token.Span.Through(right.Span)));
        else
        {
            var left = values.Pop();
            values.Push(new BinarySyntax(left, op.Token, right, left.Span.Through(right.Span)));
        }
    }

    // Keep host stack depth independent of source nesting and initializer budget.
    private ExprSyntax Expression()
    {
        Stack<Pending> operators = new();
        Stack<ExprSyntax> values = new();
        int depth = 0;
        bool needOperand = true;
        while (true)
        {
            if (needOperand)
            {
                SkipNewlines();
                if (Is("+") || Is("-"))
                {
                    var sign = Take();
                    SkipNewlines();
                    if (!Number)
                    {
                        operators.Push(new(Form.Prefix, sign, 13));
                        continue;
                    }
                    var digits = Take();
                    values.Push(new LiteralSyntax(digits, sign.Text == "-", sign.Span.Through(digits.Span)));
                }
                else if (Is("~") || Is("not"))
                {
                    int precedence = Is("not") ? 4 : 13;
                    operators.Push(new(Form.Prefix, Take(), precedence));
                    continue;
                }
                else if (Is("(") || ScalarTypes.Contains(Current.Text))
                {
                    bool cast = !Is("(");
                    var opening = Take();
                    if (cast) Require("(", "Expected '(' after the conversion type.");
                    operators.Push(new(cast ? Form.Cast : Form.Group, opening));
                    depth++;
                    continue;
                }
                else if (Number)
                {
                    var digits = Take();
                    values.Push(new LiteralSyntax(digits, false, digits.Span));
                }
                else if (Is("true") || Is("false"))
                {
                    values.Push(new BoolSyntax(Is("true"), Take().Span));
                }
                else if (Is("match")) values.Push(new MatchValueSyntax(Match(true)));
                else if (Is("if")) values.Push(ValueIf());
                else
                {
                    values.Push(new NameSyntax(Identifier()));
                }
                needOperand = false;
            }

            if (depth > 0) SkipNewlines();
            int incoming = InfixPrecedence(Current.Text);
            while (operators.TryPeek(out var top) && top.Form is Form.Prefix or Form.Infix &&
                   top.Precedence >= incoming)
                Reduce(operators.Pop(), values);
            if (incoming > 0)
            {
                operators.Push(new(Form.Infix, Take(), incoming));
                needOperand = true;
                continue;
            }

            RejectDeferred();
            if (depth == 0) return values.Pop();
            var close = Require(")", "Expected ')' to close the expression.");
            var opener = operators.Pop();
            var inner = values.Pop();
            var span = opener.Token.Span.Through(close.Span);
            values.Push(opener.Form == Form.Cast ? new CastSyntax(opener.Token, inner, span) : new GroupSyntax(inner, span));
            depth--;
        }
    }

    private SyntaxToken Identifier()
    {
        RejectDeferred();
        if (Current.Kind != TokenKind.Name) throw Syntax("Expected an identifier.");
        if (Is("goto") || Is("match") || Is("case") || Is("default") || Is("as") || Is("in") || Is("step") || IsLoop || Is("until") || Is("break") || Is("continue") || Is("if") || Is("else") || Is("return") || Is("halt") ||
            DeclarationStart || Is("main") || Is("true") || Is("false") || Is("not") ||
            InfixPrecedence(Current.Text) != 0 || ScalarTypes.Contains(Current.Text))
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
            Current.Text is not ("," or ".." or "{" or "}" or ")" or "+" or "-" or "=" or ";" or ":"))
            throw Unsupported($"'{Current.Text}'");
    }

    private SyntaxToken Require(string text, string message) => Is(text) ? Take() : throw Syntax(message);
    private void SkipSeparators() { while (Separator) Take(); }
    private void SkipNewlines() { while (Current.Kind == TokenKind.Newline) Take(); }
    private ScriptError Error(string code, string message) => new(code, message, Current.Span);
    private ScriptError Syntax(string message) => Error("ACT-SYNTAX", message);
    private ScriptError Unsupported(string feature) => Error("ACT-UNSUPPORTED", $"{feature} is unsupported in this compiler.");
}
