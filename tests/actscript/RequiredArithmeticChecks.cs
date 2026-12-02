using System.Numerics;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class WideArithmeticChecks
    {
        private void CheckRequiredArithmetic()
        {
            foreach (int width in new[] { 32, 64 })
            foreach (bool signed in new[] { false, true })
            {
                string type = (signed ? "int" : "uint") + width;
                BigInteger min = signed ? -(BigInteger.One << (width - 1)) : 0;
                BigInteger max = (BigInteger.One << (signed ? width - 1 : width)) - 1;
                BigInteger half = BigInteger.One << (width / 2);
                var pairs = new List<(BigInteger A, BigInteger B)>
                {
                    (0, 0), (0, max), (max, 0), (max, 1), (max, max), (max, max - 1),
                    (max, 2), (half - 1, half + 1), (half, half), (min, 1)
                };
                if (signed)
                    pairs.AddRange([(min, -1), (min, min), (-7, 3), (7, -3), (-7, -3)]);
                var declarations = new System.Text.StringBuilder();
                var expected = new Dictionary<string, BigInteger>();
                int index = 0;
                foreach (var (a, b) in pairs.Distinct())
                foreach (string op in new[] { "*", "/", "mod" })
                {
                    string expr = $"{type}({a}) {op} {type}({b})";
                    bool zero = b.IsZero && op != "*";
                    BigInteger value = op switch { "*" => a * b, "/" when !zero => a / b, "mod" when !zero => a % b, _ => 0 };
                    if (zero || value < min || value > max)
                    {
                        string invalid = $"const k = {expr}\nmain {{}}";
                        var diagnostic = Reject(target, $"{type} required {expr}", invalid,
                            zero ? "ACT-CONST-DIVZERO" : "ACT-CONST-RANGE");
                        Require(invalid.Substring(diagnostic.Span.Start, diagnostic.Span.Length) == op,
                            $"{type}: required arithmetic diagnostic missed '{op}'.");
                        continue;
                    }
                    string name = $"v{index++}";
                    declarations.AppendLine($"var {name}: {type} = {expr}");
                    expected.Add(name, value);
                }
                declarations.Append("main {}");
                var (image, machine) = Execute($"required-image-{type}", declarations.ToString());
                Require(image.Report.StaticInstructionCount == 1 && machine.Instructions == 1,
                    $"{type}: required arithmetic emitted runtime instructions.");
                foreach (var (name, value) in expected) Value(image, machine, name, type, value);
            }

            const string skipped = """
                const hi: uint64 = 18446744073709551615
                var a: bool = false and ((hi * hi) == 0)
                var b: bool = true or ((hi / 0) == 0)
                var c: bool = false and ((hi mod 0) == 0)
                main {}
                """;
            var (constants, cpu) = Execute("required-short-circuit", skipped);
            Value(constants, cpu, "a", "bool", 0);
            Value(constants, cpu, "b", "bool", 1);
            Value(constants, cpu, "c", "bool", 0);
            Reject(target, "overflow before explicit cast", "const k = uint64(int64(9223372036854775807) * 2)\nmain {}", "ACT-CONST-RANGE");
            Reject(target, "overflow before zero result", "const h: uint64 = 18446744073709551615\nconst k = (h * h) mod 1\nmain {}", "ACT-CONST-RANGE");
            Reject(target, "skipped ill-typed product", "const k = false and ((int64(1) * uint64(0)) == 1)\nmain {}", "ACT-TYPE");
            Reject(target, "skipped mutable divisor", "var d: uint64 = 1\nconst k = true or ((uint64(16) / d) == 16)\nmain {}", "ACT-NONCONST-INIT");
            const string runtime = """
                var product: uint64 = 0
                var q: int64 = 0
                var r: int64 = 7
                main {
                    product = uint64(18446744073709551615) * 18446744073709551615
                    q = int64(-9223372036854775808) / -1
                    r = int64(-9223372036854775808) mod -1
                }
                """;
            var (ordinary, live) = Execute("literal-only-runtime-endpoints", runtime);
            Require(ordinary.Report.Kernels?.Count == 3,
                "Ordinary literal-only expressions must exercise all three runtime kernels in this slice.");
            Value(ordinary, live, "product", "uint64", 1);
            Value(ordinary, live, "q", "int64", long.MinValue);
            Value(ordinary, live, "r", "int64", 0);
            foreach (string op in new[] { "/", "mod" })
            {
                string source = $"var x: uint64 = 0xDEAD_BEEF_F00D_CAFE\nmain {{ x = uint64(7) {op} 0 }}";
                var (build, faulted) = Execute("literal-only-zero-" + (op == "/" ? "quotient" : "remainder"),
                    source, faultStart: source.IndexOf(op, StringComparison.Ordinal));
                Value(build, faulted, "x", "uint64", 0xDEAD_BEEF_F00D_CAFEUL);
            }
        }
    }
}
