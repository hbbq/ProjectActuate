namespace ProjectActuate.ActScript;

internal sealed partial class LirLowering
{
    private void ShiftWithWideOperand(int id, MirBinary binary, HirType leftType, HirType rightType, int depth)
    {
        var span = binary.Span;
        int width = leftType.ByteWidth() * 8;
        const int count = 4;
        if (rightType.ByteWidth() > 2)
        {
            var input = TakeWide(depth + 1, binary.Right);
            LoadLimb(count, input, 0, span);
            LoadLimb(2, input, 1, span);
            for (int i = 2; i < input.Count; i++)
            {
                LoadLimb(3, input, i, span);
                _code.Add(new(LirOpcode.OR, span, 2, 3));
            }
            string countReady = OperatorLabel();
            _code.Add(new(LirOpcode.TEST, span, 2, 2));
            _code.Add(new(LirOpcode.JZ, span, Label: countReady));
            _code.Add(new(LirOpcode.MOVI, span, count, Immediate: (short)width));
            Mark(countReady, span);
            ReleaseWords(input.Slot, input.Count);
        }
        else
        {
            int register = OperandAt(depth + 1, binary.Right, span);
            _code.Add(new(LirOpcode.MOV, span, count, register));
            _registerDepth[register] = -1;
        }
        if (leftType.ByteWidth() <= 2)
        {
            int register = OperandAt(depth, binary.Left, span);
            Shift(binary, register, count, leftType.IsSigned());
        }
        else
        {
            var left = TakeWide(depth, binary.Left);
            ShiftLimbs(left, binary.Operator == "<<", leftType.IsSigned(), count, span);
            _wideValues.Add(id, left);
        }
        _values.RemoveAt(depth + 1);
        _values[depth] = id;
    }

    private void ShiftLimbs(Limbs value, bool leftShift, bool signed, int count, SourceSpan span)
    {
        const int fill = 5;
        bool signedRight = signed && !leftShift;
        if (signedRight)
        {
            LoadLimb(fill, value, value.Count - 1, span);
            _code.Add(new(LirOpcode.MOVI, span, 3, Immediate: 15));
            _code.Add(new(LirOpcode.SAR, span, fill, 3));
        }
        else _code.Add(new(LirOpcode.MOVI, span, fill, Immediate: 0));

        string inRange = OperatorLabel(), done = OperatorLabel();
        _code.Add(new(LirOpcode.MOVI, span, 3, Immediate: (short)(16 * value.Count)));
        _code.Add(new(LirOpcode.CMP, span, count, 3));
        _code.Add(new(LirOpcode.JNC, span, Label: inRange));
        for (int i = 0; i < value.Count; i++) StoreLimb(fill, value, i, span);
        _code.Add(new(LirOpcode.JMP, span, Label: done));
        Mark(inRange, span);

        // Decompose the in-range count into whole-word displacement and
        // residual bits. Traverse from the outer end so inputs can alias outputs.
        for (int words = value.Count / 2; words >= 1; words /= 2)
        {
            string smaller = OperatorLabel();
            _code.Add(new(LirOpcode.MOVI, span, 3, Immediate: (short)(16 * words)));
            _code.Add(new(LirOpcode.CMP, span, count, 3));
            _code.Add(new(LirOpcode.JNC, span, Label: smaller));
            _code.Add(new(LirOpcode.SUB, span, count, 3));
            for (int step = 0; step < value.Count; step++)
            {
                int output = leftShift ? value.Count - 1 - step : step;
                int input = leftShift ? output - words : output + words;
                if (input >= 0 && input < value.Count)
                {
                    LoadLimb(2, value, input, span);
                    StoreLimb(2, value, output, span);
                }
                else StoreLimb(fill, value, output, span);
            }
            Mark(smaller, span);
        }
        _code.Add(new(LirOpcode.TEST, span, count, count));
        _code.Add(new(LirOpcode.JZ, span, Label: done));

        // Here k and 16-k are both in 1..15. No AVM operation can mask
        // a required 16-bit shift to zero. The fill register is now free.
        const int complement = fill;
        _code.Add(new(LirOpcode.MOVI, span, complement, Immediate: 16));
        _code.Add(new(LirOpcode.SUB, span, complement, count));
        for (int step = 0; step < value.Count; step++)
        {
            int output = leftShift ? value.Count - 1 - step : step;
            int neighbor = leftShift ? output - 1 : output + 1;
            LoadLimb(2, value, output, span);
            var shift = leftShift ? LirOpcode.SHL : signedRight && output == value.Count - 1 ? LirOpcode.SAR : LirOpcode.SHR;
            _code.Add(new(shift, span, 2, count));
            if (neighbor >= 0 && neighbor < value.Count)
            {
                LoadLimb(3, value, neighbor, span);
                _code.Add(new(leftShift ? LirOpcode.SHR : LirOpcode.SHL, span, 3, complement));
                _code.Add(new(LirOpcode.OR, span, 2, 3));
            }
            StoreLimb(2, value, output, span);
        }
        Mark(done, span);
    }
}
