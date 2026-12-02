namespace ProjectActuate.ActScript;

internal sealed partial class LirLowering
{
    private readonly Dictionary<int, LirTrip> _trips = [];
    private void InitTrip(MirTripInit init)
    {
        int start = _code.Count;
        var remaining = Int128.Max(0, init.Trips - 1);
        string label = SymbolLabel(init.Counter);
        for (int offset = 0; offset < init.Counter.Type.ByteWidth(); offset += 2)
        {
            _code.Add(new(LirOpcode.MOVI, init.Span, 2, Immediate: unchecked((short)(remaining >> (offset * 8)))));
            _code.Add(new(LirOpcode.STWA, init.Span, 2, Label: label, ByteOffset: offset));
        }
        if (init.Trips == 0) _code.Add(new(LirOpcode.JMP, init.Span, Label: BlockLabel(init.Exit)));
        _trips.Add(init.Counter.Id, new(init, start, _code.Count));
    }

    private void AdvanceTrip(MirTripAdvance advance)
    {
        int start = _code.Count;
        string label = SymbolLabel(advance.Counter);
        int width = advance.Counter.Type.ByteWidth();
        _code.Add(new(LirOpcode.MOVI, advance.Span, 2, Immediate: 0));
        for (int offset = 0; offset < width; offset += 2)
        {
            _code.Add(new(LirOpcode.LDWA, advance.Span, 3, Label: label, ByteOffset: offset));
            _code.Add(new(LirOpcode.OR, advance.Span, 2, 3));
        }
        _code.Add(new(LirOpcode.JZ, advance.Span, Label: BlockLabel(advance.Exit)));
        for (int offset = 0; offset < width; offset += 2)
        {
            _code.Add(new(LirOpcode.MOVI, advance.Span, 3, Immediate: (short)(offset == 0 ? 1 : 0)));
            _code.Add(new(LirOpcode.LDWA, advance.Span, 2, Label: label, ByteOffset: offset));
            _code.Add(new(offset == 0 ? LirOpcode.SUB : LirOpcode.SBC, advance.Span, 2, 3));
            _code.Add(new(LirOpcode.STWA, advance.Span, 2, Label: label, ByteOffset: offset));
        }
        _trips[advance.Counter.Id] = _trips[advance.Counter.Id] with { Latch = start, Advanced = _code.Count };
    }
}
