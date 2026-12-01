using System;

namespace ProjectActuate.ActAsm;

internal readonly record struct SourceLocation(string File, int Line, int Column)
{
    public AssemblyException Error(string message) => new(new(File, Line, Column, message));
}

internal sealed class AssemblyException(AssemblyDiagnostic diagnostic) : Exception(diagnostic.Message)
{
    public AssemblyDiagnostic Diagnostic { get; } = diagnostic;
}

internal enum TokenKind { Name, Number, Punctuation, String }

internal readonly record struct Token(TokenKind Kind, string Text, SourceLocation Site)
{
    public bool Is(string punctuation) => Kind == TokenKind.Punctuation && Text == punctuation;

    public bool IsSymbol => Kind == TokenKind.Name && Text[0] != '.' && !IsRegisterName(Text);

    public static bool IsRegisterName(string value) =>
        value.Length >= 2 && value[0] is 'R' or 'r' && AllDigits(value.AsSpan(1), 10);

    public static bool IsSuffixHex(string value) =>
        value.Length >= 2 && value[^1] is 'H' or 'h' && AllDigits(value.AsSpan(0, value.Length - 1), 16);

    public static bool IsNamePart(char character) =>
        char.IsAsciiLetterOrDigit(character) || character == '_';

    private static bool AllDigits(ReadOnlySpan<char> digits, int radix)
    {
        foreach (char character in digits)
        {
            if (Digit(character) >= radix)
            {
                return false;
            }
        }

        return true;
    }

    public static int Digit(char character) => character switch
    {
        >= '0' and <= '9' => character - '0',
        >= 'A' and <= 'F' => character - 'A' + 10,
        >= 'a' and <= 'f' => character - 'a' + 10,
        _ => int.MaxValue,
    };
}