using System.Numerics;
using System.Text.Json;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class WideValueChecks(ProcessorTarget processor) : ProcessorExecutionChecks(processor, detailed: true)
    {
        internal void Check(ProcessorTarget small)
        {
            CheckCatalog();
            CheckTypePairs();
            CheckRanges();
            CheckComparisons();
            CheckShiftPaths();
            CheckUpdates();
            CheckBindingAndCapacity(small);
            CheckRuntimePaths();
            CheckBaseline("accepted-wide.csv", "72214ea44e733f13c34081b6de61ee460f316afd542f28a30b3bf73017b31a49");
            Console.WriteLine($"PASS Slice C measured {_rows.Count} executions on serialized AVMI.");
        }

        private void CheckCatalog()
        {
            using var catalog = ReadJson("numeric-reference-cases.json");
            var cases = catalog.RootElement.GetProperty("cases").EnumerateArray().Where(c => Text(c, "slice") == "C").ToArray();
            Require(cases.Select(c => Text(c, "id")).SequenceEqual(Enumerable.Range(32, 10).Select(i => $"N72-{i}")),
                "Slice C reference catalog is incomplete.");
            foreach (var item in cases)
            {
                string id = Text(item, "id"), source = Text(item, "source");
                var expect = item.GetProperty("expect");
                if (Text(expect, "status") == "diagnostic")
                {
                    var error = Reject(target, id, source, id == "N72-33" ? "ACT-TYPE" : "ACT-CONST-RANGE");
                    string token = Text(expect, "at");
                    Require(source.Substring(error.Span.Start, error.Span.Length) == token,
                        $"{id}: diagnostic missed {token}.");
                    Console.WriteLine($"{id}: {error.Code} at {error.Span.Line},{error.Span.Column}.");
                    continue;
                }
                var (build, cpu) = Execute(id, source);
                var live = CheckCatalogRam(expect.GetProperty("live"), build, cpu);
                if (expect.TryGetProperty("targetOffsets", out var offsets))
                    foreach (var slot in offsets.EnumerateObject())
                        Require(build.Map.Globals.Single(s => s.Name == slot.Name).Address == slot.Value.GetInt32(),
                            $"{id}: {slot.Name} has wrong offset.");
                Console.WriteLine($"{id}: {string.Join(", ", live)}; {_rows[^1]}");
            }
        }

        private void CheckTypePairs()
        {
            foreach (var a in Formats)
            foreach (var b in Formats)
            {
                string pair = a.Name + "-" + b.Name;
                string prefix = $"var a: {a.Name} = {a.Sample}\nvar b: {b.Name} = {b.Sample}\n";
                string cast = prefix + $"var r: {b.Name} = 0\n";
                bool safe = a.Min >= b.Min && a.Max <= b.Max;
                string conversion = cast + (safe ? $"var copy: {b.Name} = 0\n" : "") +
                    $"main {{ r = {b.Name}(a)" + (safe ? "; copy = a" : "") + " }";
                var (converted, machine) = Execute("cast-" + pair, conversion);
                Value(converted, machine, "r", b.Name, a.Sample);
                if (safe) Value(converted, machine, "copy", b.Name, a.Sample);
                else Reject(target, "implicit " + pair, cast + "main { r = a }", "ACT-TYPE");

                var common = Formats.FirstOrDefault(t => t.Bits >= 16 && t.Signed == (a.Signed || b.Signed) &&
                    t.Min <= BigInteger.Min(a.Min, b.Min) && t.Max >= BigInteger.Max(a.Max, b.Max));
                if (common == null)
                {
                    foreach (string op in new[] { "+", "-", "==", "<" })
                        Reject(target, "no common " + pair, prefix + $"main {{ var t = a {op} b }}", "ACT-TYPE");
                }
                else
                {
                    string source = prefix + $"var sum: {common.Name} = 0\nvar diff: {common.Name} = 0\n" +
                        "var less: bool = false\nvar same: bool = false\n" +
                        "main { sum = a + b; diff = a - b; less = a < b; same = a == b }";
                    var (build, cpu) = Execute("promote-" + pair, source);
                    foreach (var assignment in Frontend.Bind(source).Assignments)
                    {
                        Require(assignment.Value is HirBinary bin && bin.Left.Type.Spelling() == common.Name &&
                            bin.Right.Type == bin.Left.Type && bin.Type == assignment.Target.Type,
                            $"Incorrect HIR common domain for {pair}.");
                    }
                    Value(build, cpu, "sum", common.Name, a.Sample + b.Sample);
                    Value(build, cpu, "diff", common.Name, a.Sample - b.Sample);
                    Value(build, cpu, "less", "bool", a.Sample < b.Sample ? 1 : 0);
                    Value(build, cpu, "same", "bool", a.Sample == b.Sample ? 1 : 0);
                }
                if (a != b)
                    foreach (string op in new[] { "&", "^", "|" })
                        Reject(target, "bit compatibility " + pair, prefix + $"main {{ var t = a {op} b }}", "ACT-TYPE");
            }
        }

        private void CheckRanges()
        {
            foreach (var t in Formats)
            {
                string type = t.Name;
                foreach (BigInteger endpoint in new[] { t.Min, t.Max })
                {
                    ulong magnitude = (ulong)BigInteger.Abs(endpoint);
                    string sign = endpoint.Sign < 0 ? "-" : "";
                    foreach (string spelling in new[] {
                        $"{sign}0_0{magnitude}", $"{sign}0x0_{magnitude:X}", $"{sign}0b0_{magnitude:B}"
                    })
                    {
                        var symbol = Frontend.Bind($"var x: {type} = {spelling}\nmain {{}}").Symbols.Single();
                        Require(symbol.InitialValue.HasValue && BigInteger.CreateChecked(symbol.InitialValue.Value) == endpoint,
                            $"Radix spelling {spelling} changed the {type} endpoint.");
                    }
                }
                foreach (string invalid in new[] { "0x_1", "0x", "0b102", "0B_01", "1__0", "10_" })
                    Reject(target, $"{type} invalid numeral", $"var x: {type} = {invalid}\nmain {{}}", "ACT-LEX");
                string source = $"var lo: {type} = {t.Min}\nvar hi: {type} = {t.Max}\n" +
                    $"var negative: {type} = 0\nvar dec: {type} = 0\nvar inc: {type} = 0\n" +
                    "main { negative = -lo; inc = hi; inc++; dec = lo; dec-- }";
                var (build, cpu) = Execute("range-" + type, source);
                Value(build, cpu, "negative", type, -t.Min);
                Value(build, cpu, "inc", type, t.Min);
                Value(build, cpu, "dec", type, t.Max);
                Value(build, cpu, "hi", type, t.Max);
                Value(build, cpu, "lo", type, t.Min);
                Reject(target, "below " + type, $"var x: {type} = {t.Min - 1}\nmain {{}}", "ACT-CONST-RANGE");
                Reject(target, "above " + type, $"var x: {type} = {t.Max + 1}\nmain {{}}", "ACT-CONST-RANGE");
                Reject(target, "checked increment " + type, $"const x: {type} = {t.Max}\nconst y: {type} = x + 1\nmain {{}}",
                    "ACT-CONST-RANGE");
                Reject(target, "checked decrement " + type, $"const x: {type} = {t.Min}\nconst y: {type} = x - 1\nmain {{}}",
                    "ACT-CONST-RANGE");
                string literal = t.Signed ? t.Min.ToString() : "1";
                Reject(target, "checked negation " + type, $"const x: {type} = {literal}\nconst y = -x\nmain {{}}", "ACT-CONST-RANGE");
                string unsignedName = "uint" + t.Bits;
                source = $"var x: {unsignedName} = 1\nmain {{ x = -x }}";
                if (!t.Signed)
                {
                    (build, cpu) = Execute("negate-one-" + type, source);
                    Value(build, cpu, "x", type, -1);
                }
            }

            foreach ((string literal, string type, BigInteger value) in new (string, string, BigInteger)[] {
                ("32768", "int32", 32768), ("0xFFFF", "int32", 65535), ("-32769", "int32", -32769),
                ("-0x8000_0000", "int32", int.MinValue), ("0x7fff_ffff", "int32", int.MaxValue),
                ("0b1_00000000_00000000_00000000_00000000", "int64", BigInteger.One << 32),
                ("2147483648", "int64", (BigInteger)int.MaxValue + 1), ("-2147483649", "int64", (BigInteger)int.MinValue - 1),
                ("-9223372036854775808", "int64", long.MinValue), ("0x7fff_ffff_ffff_ffff", "int64", long.MaxValue)
            })
            {
                string source = $"var r: {type} = 0\nmain {{ let x = {literal}; r = x }}";
                var (build, cpu) = Execute($"infer-{value}", source);
                Require(Frontend.Bind(source).Symbols.Single(s => s.Name == "x").Type.Spelling() == type, $"Inferred wrong width for {literal}.");
                Value(build, cpu, "r", type, value);
            }
            const string contexts = """
                var u: uint64 = 0xffff_ffff_ffff_ffff
                var q: uint64 = 0
                var s: int64 = 0
                main { q = u & 18446744073709551615; s = int64(q) }
                """;
            var (context, state) = Execute("upper-unsigned-context", contexts);
            Value(context, state, "q", "uint64", ulong.MaxValue);
            Value(context, state, "s", "int64", -1);
        }
    }
}
