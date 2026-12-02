using System.Numerics;
using System.Text.Json;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class WideArithmeticChecks(ProcessorTarget processor)
        : ProcessorExecutionChecks(processor, detailed: true, arithmetic: true)
    {
        internal void Check(ProcessorTarget small)
        {
            CheckCatalog();
            CheckArithmeticPairs();
            CheckOperandPatterns();
            CheckSitesAndCapacity(small);
            CheckFaultsAndAliasing();
            CheckRequiredArithmetic();
            CheckBaseline("accepted-arithmetic.csv", "631d705ce9797c5ed357a17e83b1b2492dc04fa51e0ed796bd3c9299c68c5e9e");
            Console.WriteLine($"PASS Slice D measured {_rows.Count} executions on serialized AVMI.");
        }

        private void CheckCatalog()
        {
            using var catalog = ReadJson("numeric-reference-cases.json");
            var cases = catalog.RootElement.GetProperty("cases").EnumerateArray().Where(c => Text(c, "slice") == "D").ToArray();
            Require(cases.Select(c => Text(c, "id")).SequenceEqual(Enumerable.Range(42, 5).Select(i => $"N72-{i}")),
                "Slice D reference catalog is incomplete.");
            foreach (var item in cases)
            {
                string id = Text(item, "id"), source = Text(item, "source");
                var expect = item.GetProperty("expect");
                int? fault = Text(expect, "status") == "DivisionByZero" ? source.IndexOf(Text(expect, "at"), StringComparison.Ordinal) : null;
                var (build, cpu) = Execute(id, source, fault);
                var live = CheckCatalogRam(expect.GetProperty("live"), build, cpu);
                Require(build.Report.Kernels?.Count > 0, $"{id}: no runtime kernel.");
                Console.WriteLine($"{id}: {string.Join(", ", live)}; {_rows[^1]}");
            }
        }

        private static string ArithmeticSource(string aType, string bType, string outType, BigInteger a, BigInteger b) =>
            $"var a: {aType} = {a}\nvar b: {bType} = {b}\nvar p: {outType} = 0\nvar q: {outType} = 0\nvar r: {outType} = 0\n" +
            "main { p = a * b; q = a / b; r = a mod b }";

        private void CheckArithmeticPairs()
        {
            foreach (var a in Formats)
            foreach (var b in Formats)
            {
                string pair = $"{a.Name}-{b.Name}";
                var common = Formats.FirstOrDefault(t => t.Bits >= 16 && t.Signed == (a.Signed || b.Signed) &&
                    t.Min <= BigInteger.Min(a.Min, b.Min) && t.Max >= BigInteger.Max(a.Max, b.Max));
                if (common == null)
                {
                    foreach (string op in new[] { "*", "/", "mod" })
                        Reject(target, $"arithmetic pair {pair} {op}", $"var a: {a.Name} = 1\nvar b: {b.Name} = 1\nmain {{ var t = a {op} b }}", "ACT-TYPE");
                    continue;
                }
                string source = ArithmeticSource(a.Name, b.Name, common.Name, a.Sample, b.Sample);
                var (build, cpu) = Execute($"arithmetic-pair-{pair}", source);
                foreach (var assignment in Frontend.Bind(source).Assignments)
                    Require(assignment.Value is HirBinary binary && binary.Type.Spelling() == common.Name &&
                        binary.Left.Type == binary.Type && binary.Right.Type == binary.Type, $"{pair}: wrong arithmetic domain.");
                CheckArithmeticValues(build, cpu, common, a.Sample, b.Sample);
                Require((build.Report.Kernels?.Count ?? 0) == (common.Bits > 16 ? 3 : 0), $"{pair}: wrong number of wide kernels.");
            }
        }

        private static void CheckArithmeticValues(CompiledProgram build, AvmCpu cpu, IntegerFormat t, BigInteger a, BigInteger b)
        {
            BigInteger expectedQ = BigInteger.DivRem(a, b, out var expectedR);
            Value(build, cpu, "p", t.Name, a * b);
            Value(build, cpu, "q", t.Name, expectedQ);
            Value(build, cpu, "r", t.Name, expectedR);
            BigInteger Read(string name)
            {
                var slot = build.Map.Globals.Single(s => s.Name == name);
                return new BigInteger(Enumerable.Range(slot.Address, slot.Width).Select(cpu.ReadMemory).ToArray(),
                    isUnsigned: !t.Signed, isBigEndian: false);
            }
            BigInteger quotient = Read("q"), remainder = Read("r");
            if (expectedQ >= t.Min && expectedQ <= t.Max)
                Require(a == quotient * b + remainder, $"{a} != {quotient} * {b} + {remainder}");
            Require(BigInteger.Abs(remainder) < BigInteger.Abs(b) && (remainder.IsZero || remainder.Sign == a.Sign),
                $"{t.Name}: remainder magnitude/sign mismatch for {a} and {b}.");
        }

        private void CheckOperandPatterns()
        {
            var random = new Random(7204);
            foreach (var t in Formats.Where(f => f.Bits > 16))
            {
                string source = ArithmeticSource(t.Name, t.Name, t.Name, 0, 1);
                var build = Build(target, $"pattern-{t.Name}.act", source);
                List<(BigInteger A, BigInteger B)> pairs = [(0, 1), (1, 1), (t.Max, 1), (0, t.Max), (1, t.Max),
                    (t.Max, t.Max), (0xffff, 0xffff), (65536, 65536), (t.Max, 2), (t.Max - 1, t.Max), (t.Max, t.Max - 1)];
                if (t.Signed) pairs.AddRange([(t.Min, -1), (t.Min, t.Min), (-1, t.Min), (t.Min, 1),
                    (t.Min + 1, -3), (7, 3), (-7, 3), (7, -3), (-7, -3), (t.Min, t.Max), (t.Max, t.Min)]);
                for (int limb = 16; limb < t.Bits; limb += 16)
                {
                    var boundary = BigInteger.One << limb;
                    pairs.Add((t.Max, boundary));
                    pairs.Add((boundary, boundary + 1));
                    pairs.Add((boundary - 1, boundary - 1));
                    if (t.Signed) pairs.Add((t.Min, -boundary));
                }
                for (int i = 0; i < 16; i++)
                {
                    byte[] aa = new byte[t.Bits / 8], bb = new byte[t.Bits / 8];
                    random.NextBytes(aa);
                    random.NextBytes(bb);
                    var a = new BigInteger(aa, isUnsigned: !t.Signed);
                    var b = new BigInteger(bb, isUnsigned: !t.Signed);
                    pairs.Add((a, b.IsZero ? BigInteger.One : b));
                }
                int index = 0;
                foreach (var (a, b) in pairs.Distinct())
                {
                    var (_, cpu) = Execute($"arithmetic-pattern-{t.Name}-{++index:D2}", source, existing: build,
                        inject: machine => SetInput(build, machine, "a", a) && SetInput(build, machine, "b", b));
                    CheckArithmeticValues(build, cpu, t, a, b);
                }
            }
        }
    }
}
