using System.Globalization;
using System.Numerics;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScript;

internal static class TripCosts
{
    // ReadMap has already checked each instruction and slot against assembled bytes.
    // Certify only single-entry regions whose sole return to the header passes the
    // complete private countdown. Nested regions multiply their per-entry limits.
    internal static ResourceReport Analyze(ResourceReport report, LirProgram lir,
        IReadOnlyDictionary<string, AvmInstructionDefinition> definitions)
    {
        var labels = lir.Labels.ToDictionary(l => l.Name, l => l.InstructionIndex);
        var code = lir.Instructions;
        var branches = code.Select((op, i) => (op, i)).Where(x => x.op.IsBranch)
            .Select(x => (From: x.i, To: labels[x.op.Label!])).ToArray();
        var certified = lir.Kernels.Select(k => (k.Latch, k.Header)).ToHashSet();
        List<(int Start, int End, BigInteger Factor)> regions = [];
        List<IterationBound> bounds = [];
        foreach (var t in lir.Trips)
        {
            var init = t.Init;
            if (!labels.TryGetValue($"block_{init.Header}", out int h) ||
                !labels.TryGetValue($"block_{init.Exit}", out int end) || t.Initialized != h || t.Latch < h) continue;
            int bits = init.Counter.Type.ByteWidth() * 8;
            Int128 remaining = Int128.Max(0, init.Trips - 1);
            if (init.Trips < 0 || remaining >= (Int128.One << bits)) throw new InvalidOperationException("Countdown exceeds slot.");
            int cursor = t.Start;
            string slot = LirLowering.SymbolLabel(init.Counter);
            void Expect(LirOpcode op, int register = 0, int other = 0, short imm = 0, string? label = null, int offset = 0)
            {
                var actual = code[cursor++];
                if (actual.Opcode != op || actual.Register != register || actual.OtherRegister != other ||
                    actual.Immediate != imm || actual.Label != label || actual.ByteOffset != offset)
                    throw new InvalidOperationException("Unverified counted-loop instruction.");
            }
            for (int bit = 0; bit < bits; bit += 16)
            {
                Expect(LirOpcode.MOVI, 2, imm: unchecked((short)(remaining >> bit)));
                Expect(LirOpcode.STWA, 2, label: slot, offset: bit / 8);
            }
            string exit = $"block_{init.Exit}";
            if (init.Trips == 0) Expect(LirOpcode.JMP, label: exit);
            if (cursor != h) throw new InvalidOperationException("Misplaced countdown initialization.");
            cursor = t.Latch;
            Expect(LirOpcode.MOVI, 2);
            for (int bit = 0; bit < bits; bit += 16) { Expect(LirOpcode.LDWA, 3, label: slot, offset: bit / 8); Expect(LirOpcode.OR, 2, 3); }
            Expect(LirOpcode.JZ, label: exit);
            for (int bit = 0; bit < bits; bit += 16)
            {
                Expect(LirOpcode.MOVI, 3, imm: (short)(bit == 0 ? 1 : 0));
                Expect(LirOpcode.LDWA, 2, label: slot, offset: bit / 8);
                Expect(bit == 0 ? LirOpcode.SUB : LirOpcode.SBC, 2, 3);
                Expect(LirOpcode.STWA, 2, label: slot, offset: bit / 8);
            }
            if (cursor != t.Advanced || code.Where((op, i) => op.Label == slot &&
                !(i >= t.Start && i < h || i >= t.Latch && i < t.Advanced)).Any())
                throw new InvalidOperationException("Countdown storage escapes its template.");
            // The final unconditional jump is the only allowed edge entering the header.
            // No forward jump may bypass initialization, the zero check or decrement.
            var back = (From: end - 1, To: h);
            if (!branches.Contains(back) || code[end - 1].Opcode != LirOpcode.JMP ||
                branches.Any(b => b != back && (
                    b.To > t.Start && b.To <= h ||
                    b.To > h && b.To < end && (b.From < h || b.From >= end) ||
                    b.To > t.Latch && b.To < end && (b.From < t.Latch || b.From >= end) ||
                    b.To > t.Latch && b.To < t.Advanced))) continue;
            certified.Add(back);
            regions.Add((h, end, BigInteger.CreateChecked(init.Trips) + 1));
            bounds.Add(new(init.Span, init.Trips.ToString(CultureInfo.InvariantCulture)));
        }
        if (bounds.Count > 0) report = report with { IterationBounds = bounds };
        if (report.UnavailableBound == null || branches.Any(b => b.To <= b.From && !certified.Contains(b))) return report;
        regions.AddRange(lir.Kernels.Select(k => (k.Header, k.Latch + 1, (BigInteger)(k.Type.ByteWidth() * 8))));
        BigInteger instructions = 0, cycles = 0;
        for (int i = 0; i < code.Count; i++)
        {
            BigInteger visits = 1;
            foreach (var region in regions)
                if (i >= region.Start && i < region.End) visits *= region.Factor;
            instructions += visits;
            cycles += visits * definitions[code[i].Opcode.ToString()].Cycles;
        }
        return report with
        {
            UnavailableBound = null,
            CountedPathBound = new(instructions.ToString(CultureInfo.InvariantCulture),
            cycles.ToString(CultureInfo.InvariantCulture))
        };
    }
}
