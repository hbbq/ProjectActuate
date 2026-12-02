namespace ProjectActuate.ActScript;

internal sealed partial class LirLowering
{
    // R2/R3 operate on limbs. R4 is the dedicated loop counter and R5
    // preserves the sign of the requested signed quotient or remainder.
    private Limbs WideArithmetic(MirBinary binary, Limbs left, Limbs right)
    {
        var span = binary.Span;
        int start = _code.Count;
        bool multiply = binary.Operator == "*";
        bool quotient = binary.Operator == "/";
        bool signedDivision = !multiply && binary.Type.IsSigned();
        var accumulator = AllocateWide(binary.Type);
        if (!multiply)
        {
            CheckDivisor(right, quotient, span);
            if (signedDivision)
            {
                LoadLimb(5, left, left.Count - 1, span);
                LoadLimb(3, right, right.Count - 1, span);
                if (quotient) _code.Add(new(LirOpcode.XOR, span, 5, 3));
                ConditionalNegate(right, 3, span);
                LoadLimb(2, left, left.Count - 1, span);
                ConditionalNegate(left, 2, span);
            }
        }

        _code.Add(new(LirOpcode.MOVI, span, 2, Immediate: 0));
        for (int i = 0; i < accumulator.Count; i++) StoreLimb(2, accumulator, i, span);

        _code.Add(new(LirOpcode.MOVI, span, 4, Immediate: (short)(16 * left.Count)));
        int header = _code.Count;
        string top = OperatorLabel();
        Mark(top, span);
        if (multiply)
            MultiplyStep(left, right, accumulator, span);
        else
            DivideStep(left, right, accumulator, quotient, span);
        _code.Add(new(LirOpcode.DEC, span, 4));
        int latch = _code.Count;
        _code.Add(new(LirOpcode.JNZ, span, Label: top));

        var result = quotient ? left : accumulator;
        if (signedDivision) ConditionalNegate(result, 5, span);
        var consumed = quotient ? accumulator : left;
        ReleaseWords(consumed.Slot, consumed.Count);
        _kernels.Add(new(binary.Operator, binary.Type, span, start, header, latch, _code.Count));
        return result;
    }

    private void CheckDivisor(Limbs divisor, bool quotient, SourceSpan span)
    {
        LoadLimb(2, divisor, 0, span);
        for (int i = 1; i < divisor.Count; i++)
        {
            LoadLimb(3, divisor, i, span);
            _code.Add(new(LirOpcode.OR, span, 2, 3));
        }
        // A wide divisor has at least two words. The final OR set Z iff
        // every word was zero, and R2 itself is zero on the faulting edge.
        string nonzero = OperatorLabel();
        _code.Add(new(LirOpcode.JNZ, span, Label: nonzero));
        _code.Add(new(quotient ? LirOpcode.DIV : LirOpcode.MOD, span, 2, 2));
        Mark(nonzero, span);
    }

    private void ConditionalNegate(Limbs value, int signRegister, SourceSpan span)
    {
        string nonnegative = OperatorLabel();
        _code.Add(new(LirOpcode.TEST, span, signRegister, signRegister));
        _code.Add(new(LirOpcode.JGE, span, Label: nonnegative));
        NegateLimbs(value, span);
        Mark(nonnegative, span);
    }

    // Double the value in RAM. ADC on limb zero imports an incoming carry
    // when the caller is shifting a concatenated pair of wide values.
    // On return C holds the old most significant bit.
    private void ShiftOneLeft(Limbs value, bool carryIn, SourceSpan span)
    {
        for (int i = 0; i < value.Count; i++)
        {
            LoadLimb(2, value, i, span);
            _code.Add(new(i == 0 && !carryIn ? LirOpcode.ADD : LirOpcode.ADC, span, 2, 2));
            StoreLimb(2, value, i, span);
        }
    }

    private void MultiplyStep(Limbs multiplicand, Limbs multiplier, Limbs product, SourceSpan span)
    {
        // Consume the multiplier MSB first. After each bit the low-W
        // product is multiplicand times the prefix consumed so far.
        ShiftOneLeft(product, false, span);
        ShiftOneLeft(multiplier, false, span);
        string skipAdd = OperatorLabel();
        _code.Add(new(LirOpcode.JNC, span, Label: skipAdd));
        UpdateLimbs(product, multiplicand, LirOpcode.ADD, LirOpcode.ADC, span);
        Mark(skipAdd, span);
    }

    private void DivideStep(Limbs dividend, Limbs divisor, Limbs remainder, bool quotient, SourceSpan span)
    {
        // The shifted prefix gives trial = 2*remainder + next dividend bit.
        // Keep the W+1st bit in C until deciding whether to subtract.
        ShiftOneLeft(dividend, false, span);
        ShiftOneLeft(remainder, true, span);
        string subtract = OperatorLabel(), keep = OperatorLabel();
        _code.Add(new(LirOpcode.JC, span, Label: subtract));
        for (int i = remainder.Count - 1; i >= 0; i--)
        {
            LoadLimb(2, remainder, i, span);
            LoadLimb(3, divisor, i, span);
            _code.Add(new(LirOpcode.CMP, span, 2, 3));
            _code.Add(new(LirOpcode.JNC, span, Label: keep));
            if (i > 0) _code.Add(new(LirOpcode.JA, span, Label: subtract));
        }
        Mark(subtract, span);
        UpdateLimbs(remainder, divisor, LirOpcode.SUB, LirOpcode.SBC, span);
        if (quotient)
        {
            // The shift cleared bit zero. Set it in the consumed end of
            // the dividend, accumulating quotient bits in source-bit order.
            LoadLimb(2, dividend, 0, span);
            _code.Add(new(LirOpcode.INC, span, 2));
            StoreLimb(2, dividend, 0, span);
        }
        Mark(keep, span);
    }
}
