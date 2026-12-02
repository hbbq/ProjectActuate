using System;
using System.Collections.Generic;

namespace ProjectActuate.ActScript;

internal sealed partial class LirLowering
{
    // R0/R1 retain native expression values. Wide values live in disjoint
    // scratch runs until consumed, so a branch or nested RHS cannot clobber
    // an outer operand. Only LIR knows how many limbs a MIR value occupies.
    private readonly record struct Limbs(int Slot, int Count);
    private readonly Dictionary<int, Limbs> _wideValues = [];

    private int RentWords(int count, int? preferred = null)
    {
        int start = 0;
        if (preferred is int word && (word >= _occupiedWords.Count || !_occupiedWords[word]))
            start = word; // Only the single-word register spiller supplies a preference.
        else
        {
            int free = 0;
            while (start + free < _occupiedWords.Count && free < count)
            {
                if (!_occupiedWords[start + free])
                    free++;
                else
                {
                    start += free + 1;
                    free = 0;
                }
            }
        }
        while (_occupiedWords.Count < start + count) _occupiedWords.Add(false);
        for (int i = 0; i < count; i++) _occupiedWords[start + i] = true;
        return start;
    }

    private void ReleaseWords(int start, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (!_occupiedWords[start + i]) throw new InvalidOperationException("Temporary word released twice.");
            _occupiedWords[start + i] = false;
        }
    }

    private Limbs AllocateWide(HirType type)
    {
        int count = type.ByteWidth() / 2;
        return new(RentWords(count), count);
    }

    private Limbs PushWide(int id, HirType type)
    {
        var value = AllocateWide(type);
        _values.Add(id);
        _wideValues.Add(id, value);
        return value;
    }

    private Limbs TakeWide(int depth, int id)
    {
        if ((uint)depth >= (uint)_values.Count || _values[depth] != id || !_wideValues.Remove(id, out var limbs))
            throw new InvalidOperationException("MIR referenced a wide value outside its live definition.");
        return limbs;
    }

    private void LoadLimb(int register, Limbs value, int i, SourceSpan span) =>
        _code.Add(new(LirOpcode.LDWA, span, register, Label: TempLabel(value.Slot + i)));

    private void StoreLimb(int register, Limbs value, int i, SourceSpan span) =>
        _code.Add(new(LirOpcode.STWA, span, register, Label: TempLabel(value.Slot + i)));

    private void WideConstant(int id, MirConstant constant)
    {
        var value = PushWide(id, constant.Type);
        for (int i = 0; i < value.Count; i++)
        {
            short bits = unchecked((short)(constant.Value >> (16 * i)));
            _code.Add(new(LirOpcode.MOVI, constant.Span, 2, Immediate: bits));
            StoreLimb(2, value, i, constant.Span);
        }
    }

    private void WideLoad(int id, MirLoad load)
    {
        var value = PushWide(id, load.Type);
        for (int i = 0; i < value.Count; i++)
        {
            _code.Add(new(LirOpcode.LDWA, load.Span, 2, Label: SymbolLabel(load.Symbol), ByteOffset: 2 * i));
            StoreLimb(2, value, i, load.Span);
        }
    }

    private void WideStore(MirStore store)
    {
        if (!store.Symbol.Hidden && _values.Count != 1)
            throw new InvalidOperationException("MIR store must consume the complete assignment value.");
        var value = TakeWide(_values.Count-1, store.Value);
        for (int i = 0; i < value.Count; i++)
        {
            LoadLimb(2, value, i, store.Span);
            _code.Add(new(LirOpcode.STWA, store.Span, 2, Label: SymbolLabel(store.Symbol), ByteOffset: 2 * i));
        }
        ReleaseWords(value.Slot, value.Count);
        _values.RemoveAt(_values.Count-1);
    }

    private void WideUnary(int id, MirUnary unary)
    {
        int depth = _values.Count - 1;
        var value = TakeWide(depth, unary.Operand);
        switch (unary.Operator)
        {
            case "+":
                break;
            case "-":
                NegateLimbs(value, unary.Span);
                break;
            case "~":
                for (int i = 0; i < value.Count; i++)
                {
                    LoadLimb(2, value, i, unary.Span);
                    _code.Add(new(LirOpcode.NOT, unary.Span, 2));
                    StoreLimb(2, value, i, unary.Span);
                }
                break;
            default:
                throw new InvalidOperationException("Unknown wide unary operator.");
        }
        _wideValues.Add(id, value);
        _values[depth] = id;
    }

    private void NegateLimbs(Limbs value, SourceSpan span)
    {
        for (int i = 0; i < value.Count; i++)
        {
            // MOVI, LDWA and STWA preserve carry across adjacent words.
            _code.Add(new(LirOpcode.MOVI, span, 2, Immediate: 0));
            LoadLimb(3, value, i, span);
            _code.Add(new(i == 0 ? LirOpcode.SUB : LirOpcode.SBC, span, 2, 3));
            StoreLimb(2, value, i, span);
        }
    }

    private void WideConvert(int id, MirConvert convert, HirType source)
    {
        int depth = _values.Count - 1;
        var span = convert.Span;
        int words = convert.Type.ByteWidth() / 2;
        if (source.ByteWidth() <= 2)
        {
            int register = OperandAt(depth, convert.Operand, span);
            var result = AllocateWide(convert.Type);
            StoreLimb(register, result, 0, span);
            FillUpper(result, 1, register, source.IsSigned(), span);
            _registerDepth[register] = -1;
            _wideValues.Add(id, result);
        }
        else
        {
            var input = TakeWide(depth, convert.Operand);
            if (words <= 1)
            {
                int register = ClaimRegister(depth, span);
                LoadLimb(register, input, 0, span);
                NormalizeByte(convert.Type, register, span);
                ReleaseWords(input.Slot, input.Count);
            }
            else if (words <= input.Count)
            {
                ReleaseWords(input.Slot + words, input.Count - words);
                _wideValues.Add(id, new(input.Slot, words));
            }
            else
            {
                var result = AllocateWide(convert.Type);
                for (int i = 0; i < input.Count; i++)
                {
                    LoadLimb(2, input, i, span);
                    StoreLimb(2, result, i, span);
                }
                FillUpper(result, input.Count, 2, source.IsSigned(), span);
                ReleaseWords(input.Slot, input.Count);
                _wideValues.Add(id, result);
            }
        }
        _values[depth] = id;
    }

    private void FillUpper(Limbs result, int start, int highRegister, bool signed, SourceSpan span)
    {
        if (signed)
        {
            _code.Add(new(LirOpcode.MOVI, span, 3, Immediate: 15));
            _code.Add(new(LirOpcode.SAR, span, highRegister, 3));
        }
        else _code.Add(new(LirOpcode.MOVI, span, highRegister, Immediate: 0));
        for (int i = start; i < result.Count; i++) StoreLimb(highRegister, result, i, span);
    }

    private void WideBinary(int id, MirBinary binary, HirType leftType, HirType rightType)
    {
        int depth = _values.Count - 2;
        if (binary.Operator is "<<" or ">>")
        {
            ShiftWithWideOperand(id, binary, leftType, rightType, depth);
            return;
        }
        var left = TakeWide(depth, binary.Left);
        var right = TakeWide(depth + 1, binary.Right);
        if (left.Count != right.Count) throw new InvalidOperationException("Wide operands must agree after binding.");
        if (binary.Type == HirType.Bool)
        {
            int result = ClaimRegister(depth, binary.Span);
            WideCompare(binary, left, right, leftType.IsSigned(), result);
            ReleaseWords(left.Slot, left.Count);
        }
        else if (binary.Operator is "*" or "/" or "mod")
        {
            _wideValues.Add(id, WideArithmetic(binary, left, right));
        }
        else
        {
            var (low, upper) = binary.Operator switch
            {
                "+" => (LirOpcode.ADD, LirOpcode.ADC), "-" => (LirOpcode.SUB, LirOpcode.SBC),
                "&" => (LirOpcode.AND, LirOpcode.AND), "^" => (LirOpcode.XOR, LirOpcode.XOR),
                "|" => (LirOpcode.OR, LirOpcode.OR),
                _ => throw new InvalidOperationException("Unsupported wide MIR operator.")
            };
            UpdateLimbs(left, right, low, upper, binary.Span);
            _wideValues.Add(id, left);
        }
        ReleaseWords(right.Slot, right.Count);
        _values.RemoveAt(depth + 1);
        _values[depth] = id;
    }

    private void UpdateLimbs(Limbs left, Limbs right, LirOpcode low, LirOpcode upper, SourceSpan span)
    {
        for (int i = 0; i < left.Count; i++)
        {
            LoadLimb(2, left, i, span);
            LoadLimb(3, right, i, span);
            _code.Add(new(i == 0 ? low : upper, span, 2, 3));
            StoreLimb(2, left, i, span);
        }
    }

    private void WideCompare(MirBinary binary, Limbs left, Limbs right, bool signed, int result)
    {
        var span = binary.Span;
        string done = OperatorLabel(), setFalse = OperatorLabel();
        _code.Add(new(LirOpcode.MOVI, span, result, Immediate: 1));
        for (int i = left.Count - 1; i >= 0; i--)
        {
            LoadLimb(2, left, i, span);
            LoadLimb(3, right, i, span);
            _code.Add(new(LirOpcode.CMP, span, 2, 3));
            bool signedWord = signed && i == left.Count - 1;
            if (i == 0)
                _code.Add(new(ComparisonBranch(binary.Operator, signedWord), span, Label: done));
            else if (binary.Operator is "==" or "!=")
                _code.Add(new(LirOpcode.JNZ, span, Label: binary.Operator == "==" ? setFalse : done));
            else
            {
                string strict = binary.Operator[0] == '<' ? "<" : ">";
                _code.Add(new(ComparisonBranch(strict, signedWord), span, Label: done));
                _code.Add(new(LirOpcode.JNZ, span, Label: setFalse));
            }
        }
        Mark(setFalse, span);
        _code.Add(new(LirOpcode.MOVI, span, result, Immediate: 0));
        Mark(done, span, HirType.Bool, result);
    }
}
