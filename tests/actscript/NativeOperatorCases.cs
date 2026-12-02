using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class NativeOperatorChecks
    {
        private void CheckNativeArithmetic()
        {
            foreach ((string type, int a, int b, string promoted) in new[]
            {
                ("int8", -128, -1, "int16"), ("int8", 127, 127, "int16"),
                ("int16", -32768, -1, "int16"), ("int16", 32767, 32767, "int16"),
                ("int16", -7, 3, "int16"), ("int16", 7, -3, "int16"),
                ("int16", -7, -3, "int16"), ("int16", 0, -3, "int16"),
                ("uint8", 255, 255, "uint16"), ("uint16", 65535, 65535, "uint16"),
                ("uint16", 65535, 2, "uint16"), ("uint16", 32768, 32767, "uint16")
            })
            {
                string declarations = $"var a: {type} = {a}\nvar b: {type} = {b}";
                int productBits = (int)(((long)a * b) & 65535);
                foreach ((string op, string label, int expected) in new[]
                {
                    ("*", "mul", productBits), ("/", "div", a / b), ("mod", "rem", a % b)
                })
                {
                    string expr = $"a {op} b";
                    var value = Frontend.Bind(declarations + $"\nmain {{ var t = {expr} }}").Assignments.Single().Value;
                    Require(value is HirBinary binary && value.Type.Spelling() == promoted &&
                        binary.Left.Type == binary.Type && binary.Right.Type == binary.Type,
                        $"{type} {op} {type} must compute in {promoted}.");
                    Result($"{label}-{type}-{a}-{b}", declarations, promoted, expr, expected);
                }
            }
            Result("mixed-mul", "var a: int8 = -2\nvar b: uint8 = 255", "int16", "a * b", -510);
            Result("promoted-literal-mul", "var a: uint16 = 65535", "uint16", "a * 2", 65534);
            Result("mul-precedence", "", "int16", "20 - 3 * 4 + 8 / 4 mod 2", 8);
            Result("word-operator-boundary", "var model: int16 = 10", "int16", "model MOD 4", 2);
            CheckOrderedTypes();
        }

        private void CheckOrderedTypes()
        {
            string[] types = ["int8", "uint8", "int16", "uint16"];
            int[] samples = [-120, 253, -32765, 65534];
            string[,] common = {
                { "int16", "int16", "int16", "int32" }, { "int16", "uint16", "int16", "uint16" },
                { "int16", "int16", "int16", "int32" }, { "int32", "uint16", "int32", "uint16" }
            };
            for (int i = 0; i < types.Length; i++)
            for (int j = 0; j < types.Length; j++)
            {
                int a = samples[i], b = samples[j];
                string init = $"var a: {types[i]} = {a}\nvar b: {types[j]} = {b}";
                foreach ((string op, int expected) in new[]
                {
                    ("*", (int)((long)a * b & 65535)), ("/", a / b), ("mod", a % b),
                    ("==", a == b ? 1 : 0), ("<", a < b ? 1 : 0),
                    ("&", a & b), ("|", a | b), ("^", a ^ b)
                })
                {
                    bool bitwise = op is "&" or "|" or "^";
                    string expr = $"a {op} b", id = $"pair-{types[i]}-{op}-{types[j]}";
                    string inferred = init + $"\nmain {{ var t = {expr} }}";
                    if (bitwise && i != j) { Reject(target, id, inferred, "ACT-TYPE"); continue; }
                    if (!bitwise && common[i, j] == "int32")
                    {
                        // The C/D matrices execute mixed pairs requiring a wide common type.
                        continue;
                    }
                    string resultType = bitwise ? types[i] : op is "<" or "==" ? "bool" : common[i, j];
                    Require(Frontend.Bind(inferred).Assignments.Single().Value.Type.Spelling() == resultType,
                        $"{id}: unexpected inferred result type.");
                    Result(id, init, resultType, expr, expected);
                }
            }
        }

        private void CheckShifts()
        {
            foreach ((string type, int value, int width) in new[]
            {
                ("int8", -3, 8), ("uint8", 253, 8), ("int16", -32765, 16), ("uint16", 32771, 16),
                ("int8", 37, 8), ("int16", 22767, 16)
            })
            {
                foreach (int count in new[] { 0, 1, width - 1, width, width + 1, 16, 31, 255, 32768, 65535 }.Distinct())
                {
                    string declarations = $"var a: {type} = {value}\nvar n: uint16 = {count}";
                    int left = count >= width ? 0 : value << count;
                    int right = count >= width ? (value < 0 ? -1 : 0) : value >> count;
                    Result($"shl-{type}-{value}-{count}", declarations, type, "a << n", left);
                    Result($"shr-{type}-{value}-{count}", declarations, type, "a >> n", right);
                }
            }
            Result("literal-count-max", "var a: uint8 = 1", "uint8", "a << 18446744073709551615", 0);
            Result("literal-count-high-word", "var a: int16 = -3", "int16", "a >> 65536", -1);
            Result("signed-const-count", "const n: int16 = 1\nvar a: int8 = -3", "int8", "a >> n", -2);
            Result("explicit-count", "var n: int16 = -1\nvar a: int8 = -3", "int8", "a >> uint16(n)", -1);
            Result("shift-precedence", "", "int16", "1 << uint16(2) + 1", 8);
            Result("shift-explicit-unsigned-count", "", "int16", "1 << (uint16(2) + 1)", 8);
            Result("shift-computed-named-const", "const n = 2 + 1", "int16", "1 << n", 8);
            Result("nested-shift-spill", "var a: int8 = -96\nvar n: uint16 = 3", "int16",
                "15 - (5 - ((a >> n) + (a << n)))", -2); // -96 << 3 wraps to zero in int8.
            foreach (var (text, code) in new[]
            {
                ("main { var a = 1 << -1 }", "ACT-CONST-RANGE"),
                ("main { var a = 1 << (2 + 1) }", "ACT-TYPE"),
                ("const a = 1 << (2 + 1)\nmain {}", "ACT-TYPE"),
                ("const n: int8 = -1\nmain { var a = 1 << n }", "ACT-CONST-RANGE"),
                ("main { let n: int8 = 1; var a = 1 << n }", "ACT-TYPE"),
                ("main { var a = true >> 1 }", "ACT-TYPE"), ("main { var a = 1 >> true }", "ACT-TYPE"),
            }) Reject(target, "shift typing", text, code);
        }

        private void CheckLogicAndComparisons()
        {
            foreach (bool a in new[] { false, true })
            foreach (bool b in new[] { false, true })
            {
                string init = $"var a: bool = {a.ToString().ToLowerInvariant()}\nvar b: bool = {b.ToString().ToLowerInvariant()}";
                foreach ((string op, bool expected) in new[]
                {
                    ("and", a && b), ("or", a || b), ("xor", a ^ b), ("==", a == b), ("!=", a != b)
                }) Result($"bool-{op}-{a}-{b}", init, "bool", $"a {op} b", expected ? 1 : 0);
            }
            Result("bool-not-false", "var a: bool = false", "bool", "not a", 1);
            Result("bool-not-true", "var a: bool = true", "bool", "not a", 0);
            Result("prefix-not-grouping", "", "bool", "not 1 == 2 and true", 1);
            Result("xor-and-precedence", "", "bool", "true xor true and false", 1);
            Result("nested-infix-not", "", "bool", "true == (not false == true)", 1);
            Result("bits-precedence", "", "int16", "1 | 2 ^ 3 & 1", 3);
            Result("grouped-bits-precedence", "", "int16", "((1 | 2) ^ 3) & 1", 0);
            Result("infix-continuation", "", "bool", "2 *\n3 <= 7 and\n not false", 1);
            foreach ((string type, int a, int b) in new[]
            {
                ("int16", -32768, 32767), ("int16", 32767, -32768), ("int16", -2, -2),
                ("uint16", 65535, 0), ("uint16", 0, 65535), ("uint16", 65535, 65535),
                ("int8", -128, 127), ("uint8", 255, 128)
            })
            {
                string declarations = $"var a: {type} = {a}\nvar b: {type} = {b}";
                foreach ((string op, bool expected) in new[]
                {
                    ("==", a == b), ("!=", a != b), ("<", a < b), ("<=", a <= b), (">", a > b), (">=", a >= b)
                }) Result($"cmp-{type}-{op}-{a}-{b}", declarations, "bool", $"a {op} b", expected ? 1 : 0);
            }
            Result("mixed-signed-order", "var a: int8 = -128\nvar b: uint8 = 255", "bool", "a < b", 1);
            Result("mask-const-adapt", "var a: uint8 = 5", "uint8", "a & 3", 1);
            Result("narrow-not-sign", "var a: int8 = 1", "int16", "~a + 3", 1);
            foreach (string statement in new[]
            {
                "var r = true < false", "var r = true == 1", "var r = 0 and true", "var r = not 0",
                "var r = 1 < 2 < 3", "var r = true xor 1", "var r = int8(-1) & uint8(1)",
                "var r = uint8(2) | uint16(3)", "var r = true ^ false", "var r = ~true"
            }) Reject(target, "operator domains", $"main {{ {statement} }}", "ACT-TYPE");
            string nested = """
                var a: bool = true
                var b: bool = false
                var z: int16 = 0
                var r: bool = false
                main { r = (a and (not b or (1 / z == 1))) == (a or b) }
                """;
            var (build, cpu) = Execute("nested-joins", nested, skipped: "/");
            CheckValue(build, cpu, "r", "bool", 1);
            CheckMerges(build);

            string fault = "var z: int16 = 0\nvar r: bool = false\nmain { r = (3 mod z == 0) xor (2 / z == 1) }";
            var (_, failed) = Execute("eager-first-fault", fault, fault.IndexOf("mod", StringComparison.Ordinal));
            Require(failed.Fault?.Code == AvmFaultCode.DivisionByZero, "Missing eager left operand fault.");
            string orSource = "var z: int16 = 0\nvar g: bool = false\nvar r: bool = true\nmain { r = g or (4 / z == 1) }";
            var (orBuild, orCpu) = Execute("or-right-fault", orSource, orSource.IndexOf('/'));
            CheckValue(orBuild, orCpu, "r", "bool", 1);
        }

        private void CheckCompoundUpdates()
        {
            foreach ((string op, string type, int a, string rhs, int expected) in new[]
            {
                ("*=", "int8", -128, "-1", -128), ("*=", "uint8", 200, "3", 88),
                ("/=", "int8", -128, "-1", -128), ("mod=", "int8", -128, "-1", 0),
                ("MoD=", "int8", -7, "3", -1), ("/=", "uint16", 65535, "2", 32767),
                ("mod=", "uint16", 65535, "256", 255), ("&=", "uint8", 165, "15", 5),
                ("|=", "int8", -128, "1", -127), ("^=", "int16", -1, "255", -256),
                ("<<=", "uint8", 129, "1", 2), (">>=", "int8", -3, "uint16(8)", -1),
                (">>=", "uint16", 32768, "1", 16384)
            })
            {
                string source = $"var l: uint8 = 90\nvar x: {type} = {a}\nvar h: uint8 = 165\nmain {{ x {op} {rhs} }}";
                var (build, cpu) = Execute($"update-{op}-{type}-{a}", source);
                CheckValue(build, cpu, "x", type, expected);
                CheckValue(build, cpu, "l", "uint8", 90);
                CheckValue(build, cpu, "h", "uint8", 165);
            }
            string fail = "var prior: uint8 = 0\nvar z: int8 = 0\nvar r: int8 = -7\nmain { prior = 9; r mod= z }";
            var (failed, state) = Execute("compound-fault", fail, fail.IndexOf("mod=", StringComparison.Ordinal));
            CheckValue(failed, state, "r", "int8", -7);
            CheckValue(failed, state, "prior", "uint8", 9);
            foreach (string op in new[] { "*=", "/=", "mod=", "&=", "|=", "^=" })
                Reject(target, "compound RHS width", $"var r: uint8 = 2\nvar b: uint16 = 2\nmain {{ r {op} b }}", "ACT-TYPE");
            Reject(target, "signed shift update RHS", "var r: uint8 = 2\nvar n: int8 = 1\nmain { r <<= n }", "ACT-TYPE");
            Reject(target, "uninitialized update", "main { var r: uint8; r *= 1 }", "ACT-UNASSIGNED");
            Reject(target, "immutable update", "main { let r: uint8 = 2; r >>= 1 }", "ACT-IMMUTABLE");
            foreach (string statement in new[] { "r mod = 2", "r %= 1", "r and= true", "r = r ** 2", "r = r && r" })
            {
                var bad = Compiler.Build("invalid.act", $"var r: int16 = 1\nmain {{ {statement} }}", target);
                Require(bad.Artifact == null && bad.Diagnostics.Count > 0, $"Invalid punctuation accepted: {statement}.");
            }
        }

        private static void CheckMerges(CompiledProgram build)
        {
            var mir = build.Mir;
            var block = mir.Select((instruction, index) => (instruction, index))
                .Where(e => e.instruction is MirBlock).ToDictionary(e => ((MirBlock)e.instruction).Block, e => e.index);
            int currentBlock = 0, count = 0;
            for (int i = 0; i < mir.Count; i++)
            {
                if (mir[i] is MirBlock start) currentBlock = start.Block;
                if (mir[i] is not MirBranch branch) continue;
                count++;
                int join = block[branch.BypassBlock], rhs = block[branch.RightBlock];
                Require(rhs == i + 1 && join > rhs && branch.Condition < i &&
                    mir[branch.Condition] is MirWord { Type: HirType.Bool } &&
                    mir[join + 1] is MirMerge { Type: HirType.Bool } merge &&
                    merge.BypassPredecessor == currentBlock && merge.BypassValue == branch.Condition &&
                    block[merge.RightPredecessor] >= rhs && merge.RightValue < join &&
                    mir[merge.RightValue] is MirWord { Type: HirType.Bool }, "Broken branch edge or typed merge.");
            }
            Require(count == 3 && build.Map.ControlTargets.Count(t => t.ResultType == "bool" &&
                t.ResultRegister.HasValue) >= count, "Nested boolean branches lost their typed joins in the map.");
        }

        private void CheckConstantRules()
        {
            foreach (var (id, expression, type, expected) in new[]
            {
                ("byte-div-min", "int8(-128) / -1", "int16", 128), ("word-rem-min", "-32768 mod -1", "int16", 0),
                ("unsigned-rem", "uint16(65535) mod 256", "uint16", 255), ("shift-bitpattern", "uint8(128) << 1", "uint8", 0),
                ("shift-signed", "int8(-3) >> 1", "int8", -2), ("bool-skipped-or", "true or (1 mod 0 == 0)", "bool", 1),
                ("bit-complement", "~uint8(0)", "uint8", 255), ("bool-mixed", "not false == true and true xor false", "bool", 1)
            })
            {
                var (build, cpu) = Execute("const-" + id, $"var r: {type} = {expression}\nmain {{}}");
                CheckValue(build, cpu, "r", type, expected);
                Require(build.Report.StaticInstructionCount == 1, "Required initializer emitted runtime work.");
            }
            foreach ((string expression, string code) in new[]
            {
                ("uint16(65535) * uint16(65535)", "ACT-CONST-RANGE"),
                ("int16(-32768) * -1", "ACT-CONST-RANGE"), ("true and (3 / 0 == 0)", "ACT-CONST-DIVZERO"),
                ("false xor (1 mod 0 == 0)", "ACT-CONST-DIVZERO"), ("false and unknown", "ACT-NAME"),
                ("false and mutable", "ACT-NONCONST-INIT"), ("true or 7", "ACT-TYPE")
            }) Reject(target, "required evaluation", $"var mutable: bool = false\nconst k = {expression}\nmain {{}}", code);

            string large = string.Join('+', Enumerable.Repeat("0", 32770));
            var (shortBuild, shortCpu) = Execute("const-skipped-budget",
                $"var r: bool = false and (({large}) == 0)\nmain {{}}");
            CheckValue(shortBuild, shortCpu, "r", "bool", 0);
            Reject(target, "reached node limit", $"const k = true and (({large}) == 0)\nmain {{}}", "ACT-CONST-LIMIT");
        }
    }
}
