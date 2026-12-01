using System;
using System.Collections.Generic;

namespace ProjectActuate.ActAsm;

internal static class AssemblyLexer
{
    internal static Token[] ReadLine(string file, int line, string text)
    {
        var tokens = new List<Token>();
        int cursor = line == 1 && text.StartsWith('\uFEFF') ? 1 : 0;
        while (cursor < text.Length)
        {
            char character = text[cursor];
            if (character == ';')
            {
                break;
            }
            if (char.IsWhiteSpace(character))
            {
                cursor++;
                continue;
            }

            var site = new SourceLocation(file, line, cursor + 1);
            if (character == '"')
            {
                int closingQuote = text.IndexOf('"', cursor + 1);
                if (closingQuote < 0)
                {
                    throw site.Error("Unterminated quoted include path.");
                }
                tokens.Add(new(TokenKind.String, text[(cursor + 1)..closingQuote], site));
                cursor = closingQuote + 1;
                continue;
            }

            int start = cursor++;
            if (Token.IsNamePart(character) || character == '.')
            {
                while (cursor < text.Length && Token.IsNamePart(text[cursor]))
                {
                    cursor++;
                }

                string word = text[start..cursor];
                bool number = char.IsAsciiDigit(character) || Token.IsSuffixHex(word);
                tokens.Add(new(number ? TokenKind.Number : TokenKind.Name, word, site));
            }
            else
            {
                if (character is '<' or '>' && cursor < text.Length && text[cursor] == character)
                {
                    cursor++;
                }
                tokens.Add(new(TokenKind.Punctuation, text[start..cursor], site));
            }
        }

        return tokens.ToArray();
    }
}