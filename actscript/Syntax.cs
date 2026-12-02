using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

/// <summary>UTF-16 offsets into one source file, with one-based lines and columns.</summary>
public sealed record SourceSpan(int Start, int Length, int Line, int Column)
{
    internal SourceSpan Through(SourceSpan last) => this with { Length = last.Start + last.Length - Start };
}

public sealed record Diagnostic(string Code, string Message, SourceSpan Span, SourceSpan? Related = null)
{
    public string Severity => "error";
}

public sealed class ScriptError(string code, string message, SourceSpan span, SourceSpan? related = null)
    : Exception(message)
{
    public Diagnostic Diagnostic { get; } = new(code, message, span, related);
}

public enum TokenKind { Name, Decimal, Punctuation, DeferredLiteral, Space, Comment, DocComment, Newline, End }
public sealed record SyntaxToken(TokenKind Kind, string Text, SourceSpan Span);

public sealed record SyntaxTree(string Source, IReadOnlyList<SyntaxToken> Tokens,
    IReadOnlyList<DeclarationSyntax> Globals, IReadOnlyList<MainSyntax> Entries);
public sealed record MainSyntax(SyntaxToken Keyword, IReadOnlyList<StatementSyntax> Body, SourceSpan Span);
public abstract record StatementSyntax(SourceSpan Span);
public sealed record DeclarationSyntax(SyntaxToken Name, SyntaxToken? TypeName, ExprSyntax? Initializer,
    SourceSpan Span) : StatementSyntax(Span);
public sealed record AssignmentSyntax(SyntaxToken Name, ExprSyntax Value, SourceSpan Span) : StatementSyntax(Span);
public abstract record ExprSyntax(SourceSpan Span);
public sealed record LiteralSyntax(SyntaxToken Digits, bool Negative, SourceSpan Span) : ExprSyntax(Span);
public sealed record NameSyntax(SyntaxToken Name) : ExprSyntax(Name.Span);
public sealed record GroupSyntax(ExprSyntax Inner, SourceSpan Span) : ExprSyntax(Span);
public sealed record BinarySyntax(ExprSyntax Left, SyntaxToken Operator, ExprSyntax Right, SourceSpan Span)
    : ExprSyntax(Span);
