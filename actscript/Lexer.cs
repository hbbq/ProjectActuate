using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

internal sealed class Lexer(string source)
{
    private readonly List<SyntaxToken> _tokens = [];
    private int _offset;
    private int _line = 1;
    private int _lineStart;

    private SourceSpan Mark() => new(_offset, 0, _line, _offset - _lineStart + 1);
    private bool StartsWith(string text) => source.AsSpan(_offset).StartsWith(text, StringComparison.Ordinal);
    private static bool NamePart(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private void Emit(TokenKind kind, SourceSpan start)
    {
        var span = start with { Length = _offset - start.Start };
        _tokens.Add(new(kind, source[start.Start.._offset], span));
    }

    internal SyntaxToken[] Read()
    {
        while (_offset < source.Length)
        {
            SourceSpan start = Mark();
            char c = source[_offset];
            if (c is '\r' or '\n')
            {
                Newline();
            }
            else if (c is ' ' or '\t')
            {
                do { _offset++; } while (_offset < source.Length && source[_offset] is ' ' or '\t');
                Emit(TokenKind.Space, start);
            }
            else if (StartsWith("//"))
            {
                TokenKind kind = StartsWith("///") ? TokenKind.DocComment : TokenKind.Comment;
                while (_offset < source.Length && source[_offset] is not ('\r' or '\n')) _offset++;
                Emit(kind, start);
            }
            else if (StartsWith("/*"))
            {
                BlockComment();
            }
            else if (StartsWith(".."))
            {
                _offset += 2;
                Emit(TokenKind.Punctuation, start);
            }
            else if (NamePart(c))
            {
                while (_offset < source.Length && NamePart(source[_offset])) _offset++;
                // The word operator mod= is a single adjacent spelling; "model" remains a name.
                if (_offset < source.Length && source[_offset] == '=' &&
                    source.AsSpan(start.Start, _offset - start.Start).Equals("mod", StringComparison.OrdinalIgnoreCase))
                {
                    _offset++;
                    Emit(TokenKind.Punctuation, start);
                }
                else Emit(char.IsAsciiDigit(c) ? NumberKind(start) : TokenKind.Name, start);
            }
            else if ("{}:=;()+-*/%.[],<>!&|^~?\"".Contains(c))
            {
                _offset++;
                if (c is '<' or '>' && _offset < source.Length && source[_offset] == c) _offset++;
                if (_offset < source.Length && source[_offset] == '=' && "+-*/%=<>!&|^".Contains(c)) _offset++;
                Emit(TokenKind.Punctuation, start);
            }
            else
            {
                throw new ScriptError("ACT-LEX", $"Unexpected character U+{(int)c:X4}.", start with { Length = 1 });
            }
        }
        Emit(TokenKind.End, Mark());
        return _tokens.ToArray();
    }

    private TokenKind NumberKind(SourceSpan start)
    {
        var spelling = source.AsSpan(start.Start, _offset - start.Start);
        int radix = spelling.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16
            : spelling.StartsWith("0b", StringComparison.OrdinalIgnoreCase) ? 2 : 10;
        int first = radix == 10 ? 0 : 2;
        bool previousDigit = false;
        for (int i = first; i < spelling.Length; i++)
        {
            char c = spelling[i];
            if (c == '_' && previousDigit)
            {
                previousDigit = false;
                continue;
            }
            if (radix == 10 && char.IsAsciiLetter(c))
                return TokenKind.DeferredLiteral; // attached type/unit suffix
            bool digit = radix switch
            {
                16 => char.IsAsciiHexDigit(c),
                2 => c is '0' or '1',
                _ => char.IsAsciiDigit(c)
            };
            if (!digit) throw InvalidNumeral();
            previousDigit = true;
        }
        if (!previousDigit) throw InvalidNumeral();
        return radix == 10 ? TokenKind.Decimal : TokenKind.BasedInteger;

        ScriptError InvalidNumeral() => new("ACT-LEX",
            $"Expected base-{radix} digits with underscores only between digits.",
            start with { Length = _offset - start.Start });
    }

    private void Newline()
    {
        SourceSpan start = Mark();
        if (source[_offset] == '\r' && !StartsWith("\r\n"))
        {
            throw new ScriptError("ACT-LEX", "Use LF or CRLF for a line break.", start with { Length = 1 });
        }
        _offset += source[_offset] == '\r' ? 2 : 1;
        Emit(TokenKind.Newline, start);
        _line++;
        _lineStart = _offset;
    }

    private void BlockComment()
    {
        SourceSpan opening = Mark();
        SourceSpan chunk = opening;
        _offset += 2;
        while (_offset < source.Length)
        {
            if (StartsWith("*/"))
            {
                _offset += 2;
                Emit(TokenKind.Comment, chunk);
                return;
            }
            if (StartsWith("/*"))
            {
                throw new ScriptError("ACT-UNSUPPORTED", "Nested block comments are unsupported.", Mark() with { Length = 2 });
            }
            if (source[_offset] is '\r' or '\n')
            {
                if (chunk.Start < _offset) Emit(TokenKind.Comment, chunk);
                Newline();
                chunk = Mark();
            }
            else
            {
                _offset++;
            }
        }
        throw new ScriptError("ACT-LEX", "Unterminated block comment.", opening with { Length = 2 });
    }
}
