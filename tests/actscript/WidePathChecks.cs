using System.Numerics;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class WideValueChecks
    {
        private void CheckRuntimePaths()
        {
            const string sweep = """
                var a: uint64 = 0
                var b: uint64 = 0
                var n: uint64 = 0
                var outBits: uint64 = 0
                var ordered: bool = false
                main {
                    outBits = (a ^ (b << n)) - ((a & b) + (a | b))
                    ordered = ((int64(a) >> n) < int64(b)) or ((a == b) and (outBits != 0))
                }
                """;
            var binary = Build(target, "word-pattern.act", sweep);
            ulong state = 0xD91F_342A_15E7_6BC1;
            ulong NextBits()
            {
                state ^= state << 13;
                state ^= state >> 7;
                state ^= state << 17;
                return state;
            }
            ulong[] counts = [0, 1, 15, 16, 17, 31, 32, 33, 47, 48, 49, 63, 64, 65, 1UL << 16, 1UL << 32, 1UL << 48, ulong.MaxValue];
            for (int i = 0; i < 2 * counts.Length; ++i)
            {
                ulong a = NextBits();
                ulong b = i % 4 == 0 ? a : NextBits();
                ulong n = counts[i % counts.Length];
                var (_, cpu) = Execute($"word-pattern-{i:D2}", sweep, existing: binary, inject: machine =>
                    SetInput(binary, machine, "a", a) && SetInput(binary, machine, "b", b) && SetInput(binary, machine, "n", n));
                // BigInteger has an unbounded arithmetic shift. Cap only oversized
                // counts for the host API, then extract the specified 64 result bits.
                int shift = (int)Math.Min(n, 64UL);
                var mask = (BigInteger.One << 64) - 1;
                BigInteger left = a, right = b;
                BigInteger wanted = ((left ^ ((right << shift) & mask)) - ((left & right) + (left | right))) & mask;
                bool ordered = ((BigInteger)unchecked((long)a) >> shift) < unchecked((long)b) || (a == b && wanted != 0);
                Value(binary, cpu, "outBits", "uint64", wanted);
                Value(binary, cpu, "ordered", "bool", ordered ? 1 : 0);
            }

            const string fault = """
                var prior: uint64 = 0xFFFF_FFFF_FFFF
                var saved: uint64 = 0x7ABC_FEDC_9876_4321
                var den: uint16 = 0
                main { prior++; saved += (prior - 1) + uint64(17 / den) }
                """;
            var control = Build(target, "wide-commit.act", fault);
            var (_, failed) = Execute("wide-fault-before-store", fault, fault.IndexOf('/'), existing: control);
            Value(control, failed, "prior", "uint64", 0x1_0000_0000_0000);
            Value(control, failed, "saved", "uint64", 0x7ABC_FEDC_9876_4321);
            var (_, completed) = Execute("wide-fault-recovery-input", fault, existing: control,
                inject: machine => SetInput(control, machine, "den", 2));
            Value(control, completed, "saved", "uint64", (BigInteger)0x7ABC_FEDC_9876_4321 + 0xFFFF_FFFF_FFFF + 8);
        }
    }
}
