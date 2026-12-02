using System.Numerics;
using ProjectActuate.ActScript;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class WideArithmeticChecks
    {
        private void CheckSitesAndCapacity(ProcessorTarget small)
        {
            foreach (var t in Formats.Where(f => f.Bits > 16))
            foreach (string op in new[] { "*", "/", "mod" })
            {
                string label = op == "*" ? "mul" : op == "/" ? "div" : "rem";
                BigInteger a = t.Signed ? t.Min + 199 : t.Max - 17;
                BigInteger b = t.Signed ? -33 : 33;
                string prefix = $"var first: uint8 = 0xa5\nvar x: {t.Name} = {a}\nvar after: uint8 = 0x5a\nvar b: {t.Name} = {b}\n";
                BigInteger expected = a;
                CompiledProgram? single = null;
                for (int n = 1; n <= 2; n++)
                {
                    string source = prefix + "main { " + string.Join("; ", Enumerable.Repeat($"x {op}= b", n)) + " }";
                    var (build, cpu) = Execute($"sites-{t.Name}-{label}-{n}", source);
                    expected = op switch { "*" => expected * b, "/" => expected / b, _ => expected % b };
                    Value(build, cpu, "x", t.Name, expected);
                    Value(build, cpu, "first", "uint8", 165);
                    Value(build, cpu, "after", "uint8", 90);
                    Value(build, cpu, "b", t.Name, b);
                    Require(build.Report.Kernels?.Count == n, $"{t.Name}: expected {n} inline sites.");
                    if (single != null)
                        Require(build.Report.CodeBytes > single.Report.CodeBytes && build.Report.TemporaryBytes == single.Report.TemporaryBytes &&
                            build.Report.Kernels!.All(site => site.CodeBytes == single.Report.Kernels![0].CodeBytes),
                            $"{t.Name} {op}: repeated sites should duplicate kernel code and reuse dead scratch.");
                    single = build;
                }
            }

            // Pad a real loop-bearing image to the exact capacity. A native addition
            // changes instruction-byte parity if the loop alone ends at an odd span.
            foreach (var dev in new[] { small, target })
            {
                string source = "var x: uint32 = 3\nmain { x *= x }";
                var baseBuild = Build(target, "capacity-control.act", source);
                int capacity = dev.RamBytes - dev.ReservedTopBytes;
                if (((capacity - baseBuild.Report.InitialImageBytes) & 1) != 0)
                {
                    source = "var x: uint32 = 3\nmain { x *= x; var marker = 1 + 1 }";
                    baseBuild = Build(target, "capacity-control.act", source);
                }
                int pad = capacity - baseBuild.Report.InitialImageBytes;
                Require(pad >= 0 && pad % 2 == 0, $"No generated multiply fits {dev.RamBytes} with an even pad.");
                string padding = string.Concat(Enumerable.Range(0, pad / 2).Select(i => $"var pad{i}: uint16 = 0\n"));
                var (fit, cpu) = Execute($"arithmetic-capacity-{dev.RamBytes}", padding + source, executionTarget: dev);
                Require(fit.Report.FreeBytes == 0 && fit.Report.InitialImageBytes == capacity, "Loop exact-fit accounting failed.");
                Value(fit, cpu, "x", "uint32", 9);
                // Inserting a final byte before the terminating HALT would need a new
                // instruction. Shrink the available budget by one to test that byte.
                Reject(dev with { ReservedTopBytes = dev.ReservedTopBytes + 1 }, "kernel one byte over", padding + source, "ACT-TARGET-FIT");
                Reject(dev, "extra kernel data exceeds original capacity", "var extra: uint16 = 0\n" + padding + source, "ACT-TARGET-FIT");
            }
        }

        private void CheckFaultsAndAliasing()
        {
            foreach (var t in Formats.Where(f => f.Bits > 16))
            {
                foreach (string op in new[] { "/", "mod" })
                foreach (bool compound in new[] { true, false })
                {
                    string update = compound ? $"saved {op}= den" : $"saved = prior {op} den";
                    string src = $"var first: uint8 = 0xa5\nvar saved: {t.Name} = {t.Sample}\nvar after: uint8 = 0x5a\n" +
                        $"var den: {t.Name} = 0\nvar prior: {t.Name} = 65535\nmain {{ prior++; {update} }}";
                    int at = src.LastIndexOf(op, StringComparison.Ordinal);
                    var (build, cpu) = Execute($"zero-{t.Name}-{(op == "/" ? "div" : "rem")}-{(compound ? "update" : "assign")}", src, at);
                    Value(build, cpu, "prior", t.Name, 65536);
                    Value(build, cpu, "saved", t.Name, t.Sample);
                    Value(build, cpu, "first", "uint8", 165);
                    Value(build, cpu, "after", "uint8", 90);
                }
                foreach (string op in new[] { "*", "/", "mod" })
                {
                    string src = $"var x: {t.Name} = {t.Sample}\nmain {{ x {op}= x }}";
                    var (build, cpu) = Execute($"alias-{t.Name}-{(op == "*" ? "mul" : op == "/" ? "div" : "rem")}", src);
                    Value(build, cpu, "x", t.Name, op == "*" ? t.Sample * t.Sample : op == "/" ? 1 : 0);
                }
            }
            const string nested = """
                var tag: uint8 = 0xa5
                var x: int64 = -281474976710657
                var y: int64 = 65537
                var r: int64 = 0x2357_4567_9988_aabb
                var last: uint8 = 0x5a
                main { r += (x * y) / (y mod 23) }
                """;
            var (nestedBuild, nestedCpu) = Execute("nested-kernel-lifetimes", nested);
            long product = unchecked(-281474976710657L * 65537L);
            BigInteger want = (BigInteger)0x235745679988aabb + product / (65537 % 23);
            Value(nestedBuild, nestedCpu, "r", "int64", want);
            Value(nestedBuild, nestedCpu, "tag", "uint8", 165);
            Value(nestedBuild, nestedCpu, "last", "uint8", 90);

            foreach (string logical in new[] { "and", "or" })
            foreach (string op in new[] { "/", "mod" })
            {
                bool gate = logical == "or";
                string name = $"short-{logical}-{(op == "/" ? "div" : "rem")}";
                string source = $"var gate: bool = {(gate ? "true" : "false")}\nvar den: uint64 = 0\nvar result: bool = true\n" +
                    $"main {{ result = gate {logical} ((uint64(1) {op} den) == 1) }}";
                var (built, cpu) = Execute(name + "-skipped", source, skipped: op);
                Value(built, cpu, "result", "bool", gate ? 1 : 0);
                var (_, fault) = Execute(name + "-taken", source, source.LastIndexOf(op, StringComparison.Ordinal), existing: built,
                    inject: machine => SetInput(built, machine, "gate", gate ? 0 : 1));
                Value(built, fault, "result", "bool", 1);
            }
            const string order = "var a: uint64 = 5\nvar r: uint64 = 13\nmain { r = (a mod 0) + (a / 0) }";
            var (ordered, state) = Execute("wide-left-fault-first", order, order.IndexOf("mod", StringComparison.Ordinal), skipped: "/");
            Value(ordered, state, "r", "uint64", 13);
            Reject(target, "unsafe wide compound RHS", "var x: int32 = 1\nvar y: int64 = 2\nmain { x *= y }", "ACT-TYPE");
        }
    }
}
