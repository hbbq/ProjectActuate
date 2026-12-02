using System;
using System.Globalization;

namespace ProjectActuate.ActScript;

internal sealed partial class LirLowering
{
    private int _nextOperatorLabel;
    private string OperatorLabel() => "operator_" + (_nextOperatorLabel++).ToString(CultureInfo.InvariantCulture);

    private void LowerUnary(int id, MirUnary unary)
    {
        int register = ReplaceTop(id, unary.Operand, unary.Span);
        switch (unary.Operator)
        {
            case "+":
                break;
            case "-":
                _code.Add(new(LirOpcode.NEG, unary.Span, register));
                NormalizeByte(unary.Type, register, unary.Span);
                break;
            case "~":
                _code.Add(new(LirOpcode.NOT, unary.Span, register));
                if (unary.Type == HirType.UInt8) NormalizeByte(unary.Type, register, unary.Span);
                break;
            case "not":
                _code.Add(new(LirOpcode.MOVI, unary.Span, 2, Immediate: 1));
                _code.Add(new(LirOpcode.XOR, unary.Span, register, 2));
                break;
            default:
                throw new InvalidOperationException("Unknown unary operator in MIR.");
        }
    }

    private void LowerBinary(int id, MirBinary binary, HirType operandType)
    {
        int depth = _values.Count - 2;
        int left = OperandAt(depth, binary.Left, binary.Span);
        int right = OperandAt(depth + 1, binary.Right, binary.Span);
        bool signed = operandType is HirType.Int8 or HirType.Int16;
        switch (binary.Operator)
        {
            case "==": case "!=": case "<": case "<=": case ">": case ">=":
                Compare(binary, left, right, signed);
                break;
            case "<<": case ">>":
                Shift(binary, left, right, signed);
                break;
            default:
                var opcode = binary.Operator switch
                {
                    "+" => LirOpcode.ADD, "-" => LirOpcode.SUB, "*" => LirOpcode.MUL,
                    "/" => signed ? LirOpcode.SDIV : LirOpcode.DIV,
                    "mod" => signed ? LirOpcode.SMOD : LirOpcode.MOD,
                    "&" => LirOpcode.AND, "|" => LirOpcode.OR, "^" or "xor" => LirOpcode.XOR,
                    _ => throw new InvalidOperationException("Unknown eager binary operator in MIR.")
                };
                _code.Add(new(opcode, binary.Span, left, right));
                break;
        }
        _values.RemoveAt(depth + 1);
        _values[depth] = id;
        _registerDepth[right] = -1;
    }

    private void Compare(MirBinary binary, int left, int right, bool signed)
    {
        var span = binary.Span;
        string done = OperatorLabel();
        _code.Add(new(LirOpcode.CMP, span, left, right));
        _code.Add(new(LirOpcode.MOVI, span, left, Immediate: 1)); // MOVI preserves CMP flags.
        _code.Add(new(ComparisonBranch(binary.Operator, signed), span, Label: done));
        _code.Add(new(LirOpcode.MOVI, span, left, Immediate: 0));
        Mark(done, span, HirType.Bool, left);
    }

    private static LirOpcode ComparisonBranch(string op, bool signed) => op switch
    {
        "==" => LirOpcode.JZ, "!=" => LirOpcode.JNZ,
        "<" => signed ? LirOpcode.JL : LirOpcode.JNC,
        "<=" => signed ? LirOpcode.JLE : LirOpcode.JBE,
        ">" => signed ? LirOpcode.JG : LirOpcode.JA,
        ">=" => signed ? LirOpcode.JGE : LirOpcode.JC,
        _ => throw new InvalidOperationException("Unknown comparison in MIR.")
    };

    private void Shift(MirBinary binary, int left, int right, bool signed)
    {
        var span = binary.Span;
        int width = binary.Type.ByteWidth() * 8;
        bool signedRight = signed && binary.Operator == ">>";
        string apply = OperatorLabel();
        _code.Add(new(LirOpcode.MOVI, span, 2, Immediate: (short)width));
        _code.Add(new(LirOpcode.CMP, span, right, 2));
        _code.Add(new(LirOpcode.JNC, span, Label: apply)); // unsigned count < operand width
        if (signedRight)
        {
            // The input is sign-extended. Shifting by W-1 gives exactly the sign fill.
            _code.Add(new(LirOpcode.MOVI, span, right, Immediate: (short)(width - 1)));
        }
        else
        {
            // Shifting a zero word yields the same zero for every hardware-masked count.
            _code.Add(new(LirOpcode.MOVI, span, left, Immediate: 0));
        }
        Mark(apply, span);
        var opcode = binary.Operator == "<<" ? LirOpcode.SHL : signedRight ? LirOpcode.SAR : LirOpcode.SHR;
        _code.Add(new(opcode, span, left, right));
        if (binary.Operator == "<<") NormalizeByte(binary.Type, left, span);
    }
}
