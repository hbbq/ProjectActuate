using System;

namespace ProjectActuate.ActAsm;

internal static class AssemblyExpression
{
    public static long Evaluate(Token[] tokens, Func<Token, long> resolve)
    {
        var parser = new Parser(tokens, resolve);
        long value = parser.Parse();
        if (parser.Cursor != tokens.Length)
        {
            Token next = tokens[parser.Cursor];
            throw next.Site.Error($"Unexpected '{next.Text}' in integer expression.");
        }

        return value;
    }

    private sealed class Parser(Token[] tokens, Func<Token, long> resolve)
    {
        public int Cursor { get; private set; }

        public long Parse(int minimumPrecedence = 1, int depth = 0)
        {
            if (depth >= 128)
            {
                throw tokens[Math.Min(Cursor, tokens.Length - 1)].Site.Error("Integer expression is nested too deeply.");
            }

            long result = ReadPrefix(depth);
            while (Cursor < tokens.Length)
            {
                Token operation = tokens[Cursor];
                int precedence = Precedence(operation);
                if (precedence < minimumPrecedence)
                {
                    break;
                }

                Cursor++;
                long right = Parse(precedence + 1, depth + 1);
                result = Apply(operation, result, right);
            }

            return result;
        }

        private long ReadPrefix(int depth)
        {
            if (Cursor == tokens.Length)
            {
                throw tokens[^1].Site.Error("Expected an integer expression.");
            }

            Token token = tokens[Cursor++];
            if (token.Is("("))
            {
                long parenthesized = Parse(depth: depth + 1);
                if (Cursor == tokens.Length || !tokens[Cursor].Is(")"))
                {
                    throw token.Site.Error("Missing ')' in integer expression.");
                }

                Cursor++;
                return parenthesized;
            }

            if (token.Is("-") && Cursor < tokens.Length && tokens[Cursor].Kind == TokenKind.Number)
            {
                return ReadNumber(tokens[Cursor++], negative: true);
            }

            if (token.Is("+") || token.Is("-") || token.Is("~"))
            {
                long operand = ReadNestedPrefix(depth, token);
                try
                {
                    return token.Text switch { "-" => checked(-operand), "~" => ~operand, _ => operand };
                }
                catch (OverflowException)
                {
                    throw token.Site.Error("Integer expression exceeds the signed 64-bit range.");
                }
            }

            if (token.Kind == TokenKind.Number)
            {
                return ReadNumber(token);
            }
            if (token.IsSymbol)
            {
                return resolve(token);
            }
            if (token.Kind == TokenKind.Name && Token.IsRegisterName(token.Text))
            {
                throw token.Site.Error($"Register '{token.Text}' cannot be used in an integer expression.");
            }

            throw token.Site.Error($"Expected an integer expression, found '{token.Text}'.");
        }

        private long ReadNestedPrefix(int depth, Token token)
        {
            if (depth >= 127)
            {
                throw token.Site.Error("Integer expression is nested too deeply.");
            }

            return ReadPrefix(depth + 1);
        }

        private static int Precedence(Token token)
        {
            if (token.Kind != TokenKind.Punctuation)
            {
                return 0;
            }

            return token.Text switch
            {
                "|" => 1,
                "^" => 2,
                "&" => 3,
                "<<" or ">>" => 4,
                "+" or "-" => 5,
                "*" or "/" or "%" => 6,
                _ => 0,
            };
        }
    }

    private static long ReadNumber(Token token, bool negative = false)
    {
        ReadOnlySpan<char> digits = token.Text.AsSpan();
        int radix = 10;
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            digits = digits[2..];
            radix = 16;
        }
        else if (digits.StartsWith("0b", StringComparison.OrdinalIgnoreCase) && !Token.IsSuffixHex(token.Text))
        {
            digits = digits[2..];
            radix = 2;
        }
        else if (Token.IsSuffixHex(token.Text))
        {
            digits = digits[..^1];
            radix = 16;
        }

        if (digits.IsEmpty)
        {
            throw token.Site.Error($"Invalid integer literal '{token.Text}'.");
        }

        long value = 0;
        foreach (char character in digits)
        {
            int digit = Token.Digit(character);
            if (digit >= radix)
            {
                throw token.Site.Error($"Invalid integer literal '{token.Text}'.");
            }

            try
            {
                value = negative ? checked(value * radix - digit) : checked(value * radix + digit);
            }
            catch (OverflowException)
            {
                throw token.Site.Error($"Integer literal '{token.Text}' exceeds the signed 64-bit range.");
            }
        }

        return value;
    }

    private static long Apply(Token operation, long left, long right)
    {
        try
        {
            return operation.Text switch
            {
                "+" => checked(left + right),
                "-" => checked(left - right),
                "*" => checked(left * right),
                "/" => left / right,
                "%" => left == long.MinValue && right == -1 ? 0 : left % right,
                "|" => left | right,
                "^" => left ^ right,
                "&" => left & right,
                "<<" => Shift(operation, left, right, leftShift: true),
                ">>" => Shift(operation, left, right, leftShift: false),
                _ => throw new InvalidOperationException("Unsupported expression operator."),
            };
        }
        catch (DivideByZeroException)
        {
            throw operation.Site.Error("Division by zero in integer expression.");
        }
        catch (OverflowException)
        {
            throw operation.Site.Error("Integer expression exceeds the signed 64-bit range.");
        }
    }

    private static long Shift(Token operation, long left, long right, bool leftShift)
    {
        if (right is < 0 or > 63)
        {
            throw operation.Site.Error("Shift count must be between 0 and 63.");
        }

        int amount = (int)right;
        if (!leftShift)
        {
            return left >> amount;
        }

        long value = left << amount;
        if ((value >> amount) != left)
        {
            throw new OverflowException();
        }

        return value;
    }
}