using System.Numerics;
using ProjectActuate.ActScript;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class WideValueChecks
    {
        private void CheckComparisons()
        {
            foreach (var t in Formats.Where(f => f.Bits >= 32))
            {
                string type = t.Name;
                string prefix = $"var a: {type} = 0\nvar b: {type} = 0\n";
                (string op, string result)[] ops = [("==", "eq"), ("!=", "ne"), ("<", "lt"), ("<=", "le"), (">", "gt"), (">=", "ge")];
                string source = prefix + string.Join('\n', ops.Select(p => $"var {p.result}: bool = false")) +
                    "\nmain { " + string.Join("; ", ops.Select(p => $"{p.result} = a {p.op} b")) + " }";
                var artifact = Build(target, $"ordering-{type}.act", source);
                List<(BigInteger A, BigInteger B)> pairs = [(t.Min, t.Max), (t.Max, t.Min), (t.Min, t.Min), (t.Max, t.Max)];
                for (int bit = 0; bit < t.Bits; bit += 16)
                {
                    BigInteger a = (BigInteger)0x8000 << bit, b = (BigInteger)0x7fff << bit;
                    if (a > t.Max) a -= BigInteger.One << t.Bits;
                    pairs.Add((a, b));
                    pairs.Add((b, a));
                    if (t.Signed && bit < t.Bits - 16) pairs.Add((t.Min + a, t.Min + b));
                }
                int index = 0;
                foreach (var (a, b) in pairs.Distinct())
                {
                    var (build, cpu) = Execute($"ordering-{type}-{++index}", source, existing: artifact,
                        inject: c => SetInput(artifact, c, "a", a) && SetInput(artifact, c, "b", b));
                    bool[] expected = [a == b, a != b, a < b, a <= b, a > b, a >= b];
                    for (int i = 0; i < ops.Length; i++)
                        Value(build, cpu, ops[i].result, "bool", expected[i] ? 1 : 0);
                }
            }
        }

        private void CheckShiftPaths()
        {
            foreach (var t in Formats)
            {
                string type = t.Name;
                BigInteger pos = (BigInteger)0x1234fedc789a4321 & t.Max;
                string source = $"var a: {type} = 0\nvar n: uint64 = 0\nvar left: {type} = 0\nvar right: {type} = 0\n" +
                    "main { left = a << n; right = a >> n }";
                var artifact = Build(target, $"shift-{type}.act", source);
                var counts = new HashSet<BigInteger> { 0, 1, t.Bits - 1, t.Bits, t.Bits + 1,
                    BigInteger.One << 16, BigInteger.One << 32, BigInteger.One << 48, ulong.MaxValue };
                for (int limb = 16; limb <= t.Bits; limb += 16)
                    for (int d = -1; d <= 1; d++) counts.Add(limb + d);
                foreach (BigInteger n in counts.Order())
                foreach (BigInteger a in t.Signed ? new[] { pos, t.Min + pos } : new[] { pos | (BigInteger.One << (t.Bits - 1)) })
                {
                    var (build, cpu) = Execute($"shift-{type}-{(a.Sign < 0 ? "negative" : "positive")}-{n}", source,
                        existing: artifact, inject: c => SetInput(artifact, c, "a", a) && SetInput(artifact, c, "n", n));
                    BigInteger left = n >= t.Bits ? 0 : a << (int)n;
                    BigInteger right = n >= t.Bits ? (a.Sign < 0 ? -1 : 0) : a >> (int)n;
                    Value(build, cpu, "left", type, left);
                    Value(build, cpu, "right", type, right);
                }
                // Compare independently folded globals with runtime shifts of the same typed operands.
                string constants = $"const k: {type} = {t.Sample}\nconst n: uint64 = 17\n" +
                    $"var cl: {type} = k << n\nvar cr: {type} = k >> n\nvar a: {type} = k\n" +
                    $"var l: {type} = 0\nvar r: {type} = 0\nmain {{ l = a << n; r = a >> n }}";
                var (checkedImage, live) = Execute("constant-shift-" + type, constants);
                foreach (string symbol in new[] { "cl", "l" }) Value(checkedImage, live, symbol, type, t.Sample << 17);
                foreach (string symbol in new[] { "cr", "r" }) Value(checkedImage, live, symbol, type, t.Sample >> 17);
            }
        }

        private void CheckUpdates()
        {
            foreach (var t in Formats.Where(f => f.Bits >= 32))
            {
                string type = t.Name;
                BigInteger a = t.Sample, b = (BigInteger)0x2a5a1234abcd56ef & t.Max;
                foreach ((string op, BigInteger expected) in new (string, BigInteger)[] {
                    ("+", a + b), ("-", a - b), ("&", a & b), ("^", a ^ b), ("|", a | b),
                    ("<<", a << 17), (">>", a >> 17)
                })
                {
                    bool shift = op is "<<" or ">>";
                    string rhsType = shift ? "uint32" : type;
                    BigInteger rhs = shift ? 17 : b;
                    string source = $"var before: uint8 = 0xA5\nvar x: {type} = {a}\nvar after: uint8 = 0x5A\n" +
                        $"var rhs: {rhsType} = {rhs}\nmain {{ x {op}= rhs }}";
                    var (build, cpu) = Execute($"compound-{type}-{op}", source);
                    Value(build, cpu, "x", type, expected);
                    Value(build, cpu, "before", "uint8", 165);
                    Value(build, cpu, "after", "uint8", 90);
                    Value(build, cpu, "rhs", rhsType, rhs);
                }
                string folds = $"const k: {type} = {a}\nconst p: {type} = {b}\n" +
                    $"var invert: {type} = ~k\nvar bits: {type} = k ^ p\nvar order: bool = k < p\n" +
                    $"var plus: {type} = {type}(0) + p\nvar minus: {type} = p - 1\n" +
                    $"var x: {type} = {a}\nvar y: {type} = {b}\nvar bitrun: {type} = 0\n" +
                    "main { bitrun = x ^ y; x = ~x; y = y - 1 }";
                var (constant, state) = Execute("constant-runtime-" + type, folds);
                foreach (string s in new[] { "invert", "x" }) Value(constant, state, s, type, ~a);
                foreach (string s in new[] { "bits", "bitrun" }) Value(constant, state, s, type, a ^ b);
                Value(constant, state, "order", "bool", a < b ? 1 : 0);
                Value(constant, state, "plus", type, b);
                foreach (string s in new[] { "minus", "y" }) Value(constant, state, s, type, b - 1);
            }

            // Exercise every possible carry/borrow propagation distance independently.
            foreach (int top in new[] { 16, 32, 48, 64 })
            {
                BigInteger next = BigInteger.One << top;
                string source = $"var plus: uint64 = {next - 1}\nvar minus: uint64 = {next & ulong.MaxValue}\n" +
                    "main { plus++; minus-- }";
                var (build, cpu) = Execute($"carry-borrow-{top}", source);
                Value(build, cpu, "plus", "uint64", next);
                Value(build, cpu, "minus", "uint64", next - 1);
            }
            const string alias = """
                var before: uint8 = 0xaa
                var x: uint64 = 0x0001_0000_ffff_0010
                var after: uint8 = 0xbb
                main { x += x; x = x - (x - (x + (x ^ x))); x >>= uint8(x) }
                """;
            BigInteger doubled = (BigInteger)0x00010000ffff0010 * 2;
            var (aliasBuild, aliasCpu) = Execute("nested-aliased-inputs", alias);
            Value(aliasBuild, aliasCpu, "x", "uint64", doubled >> 32);
            Value(aliasBuild, aliasCpu, "before", "uint8", 0xaa);
            Value(aliasBuild, aliasCpu, "after", "uint8", 0xbb);
        }

        private void CheckBindingAndCapacity(ProcessorTarget small)
        {
            foreach (var (source, code) in new[] {
                ("const k = int32(2147483647) + 1\nmain {}", "ACT-CONST-RANGE"),
                ("const k = int64(2147483647 + 1)\nmain {}", "ACT-CONST-RANGE"),
                ("var r: int64 = (32767 + 1) - 1\nmain {}", "ACT-CONST-RANGE"),
                ("main { var x: int64; x++ }", "ACT-UNASSIGNED"),
                ("main { let x = uint64(0); x += 1 }", "ACT-IMMUTABLE"),
                ("main { const x = uint32(0); x-- }", "ACT-IMMUTABLE"),
                ("main { var x: int32 = 1; var y: int64 = 2; x += y }", "ACT-TYPE"),
                ("main { var x = uint64(1) << int64(3) }", "ACT-TYPE"),
                ("const x: int64 = -1\nconst y = uint32(1) << x\nmain {}", "ACT-CONST-RANGE"),
                ("main { var x = uint64(true) }", "ACT-TYPE"),
            }) Reject(target, "wide binding", source, code);

            const string transition = """
                const k: int64 = 255
                var b: uint8 = k
                var m: uint32 = 0
                var s: int64 = 0
                main { var a = int32(1) << 16; var p: uint32 = 1; let q = int64(1); m = uint32(a) + p; s = q }
                """;
            var (tr, machine) = Execute("previously-deferred", transition);
            Value(tr, machine, "b", "uint8", 255);
            Value(tr, machine, "m", "uint32", 65537);
            Value(tr, machine, "s", "int64", 1);

            foreach (var device in new[] { small, target })
            {
                int dataBytes = device.RamBytes - device.ReservedTopBytes - 1;
                string declarations = string.Concat(Enumerable.Range(0, dataBytes / 8).Select(i => $"var w{i}: uint64 = 0\n")) +
                    string.Concat(Enumerable.Range(0, dataBytes % 8).Select(i => $"var b{i}: uint8 = {i}\n"));
                string source = declarations + "main {}";
                var (fit, cpu) = Execute($"capacity-{device.RamBytes}", source, executionTarget: device);
                Require(cpu.PC == dataBytes + 1 && fit.Report.Entry == dataBytes && fit.Report.FreeBytes == 0,
                    $"Wide layout failed exact {device.RamBytes}-byte RAM capacity.");
                Reject(device, "one over wide capacity", declarations + "var extra: uint8 = 0\nmain {}", "ACT-TARGET-FIT");
            }
        }
    }
}
