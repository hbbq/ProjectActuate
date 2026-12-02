using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class NativeOperatorChecks(ProcessorTarget processor) : ProcessorExecutionChecks(processor)
    {
        internal void Check()
        {
            CheckCatalog();
            CheckNativeArithmetic();
            CheckShifts();
            CheckLogicAndComparisons();
            CheckCompoundUpdates();
            CheckConstantRules();
            CheckBaseline("accepted-native.csv", "93ba3f15ac729467e5cbc220e2e546092617da04fd1213a0988d08434f61ed32");
            Console.WriteLine($"PASS Slice B measured {_rows.Count} executable cases on serialized AVMI.");
        }

        private void CheckCatalog()
        {
            using var catalog = ReadJson("numeric-reference-cases.json");
            var cases = catalog.RootElement.GetProperty("cases").EnumerateArray()
                .Where(c => Text(c, "slice") == "B").ToArray();
            Require(cases.Select(c => Text(c, "id")).SequenceEqual(Enumerable.Range(16, 16).Select(i => $"N72-{i}")),
                "Slice B reference catalog is incomplete.");
            foreach (var item in cases)
            {
                string id = Text(item, "id"), source = Text(item, "source");
                var expect = item.GetProperty("expect");
                string status = Text(expect, "status");
                if (status == "diagnostic")
                {
                    string code = id switch
                    {
                        "N72-18" => "ACT-CONST-RANGE", "N72-31" => "ACT-CONST-DIVZERO",
                        "N72-25" or "N72-27" => "ACT-TYPE", _ => throw new InvalidOperationException(id)
                    };
                    var error = Reject(target, id, source, code);
                    string at = Text(expect, "at");
                    int start = source.LastIndexOf(at, StringComparison.Ordinal);
                    Require(start >= 0 && error.Span.Start < start + at.Length && error.Span.Start + error.Span.Length > start,
                        $"{id}: diagnostic missed '{at}'.");
                    Console.WriteLine($"{id}: {error.Code} at {error.Span.Line},{error.Span.Column}.");
                    continue;
                }

                int? fault = status == "DivisionByZero" ? source.IndexOf(Text(expect, "at"), StringComparison.Ordinal) : null;
                string? skipped = expect.TryGetProperty("unvisitedOperator", out var skip) ? skip.GetString() : null;
                var (build, cpu) = Execute(id, source, fault, skipped);
                var live = CheckCatalogRam(expect.GetProperty("live"), build, cpu);
                Console.WriteLine($"{id}: {string.Join(", ", live)}; {_rows[^1]}");
                if (id == "N72-20")
                {
                    var gate = build.Map.Globals.Single(s => s.Name == "gate");
                    var (again, faulted) = Execute(id + "-same-image-gate01", source, source.IndexOf('/'),
                        existing: build, inject: state => state.TryWriteMemory(gate.Address, 1));
                    CheckValue(again, faulted, "r", "bool", 1);
                    Console.WriteLine($"{id} gate changed at paused entry: {_rows[^1]}");
                    var den = build.Map.Globals.Single(s => s.Name == "den");
                    var (taken, halted) = Execute(id + "-same-image-gate01-den14", source, existing: build,
                        inject: state => state.TryWriteMemory(gate.Address, 1) && state.TryWriteMemory(den.Address, 14));
                    CheckValue(taken, halted, "r", "bool", 0);
                    Console.WriteLine($"{id} RHS reached with divisor 14: {_rows[^1]}");
                }
            }
        }

        private void Result(string id, string declarations, string type, string expression, int expected)
        {
            string source = $"{declarations}\nvar r: {type} = {(type == "bool" ? "false" : "0")}\nmain {{ r = {expression} }}";
            var (build, cpu) = Execute(id, source);
            CheckValue(build, cpu, "r", type, expected);
        }

        private static void CheckValue(CompiledProgram build, AvmCpu cpu, string name, string type, int expected)
        {
            var slot = build.Map.Globals.Single(s => s.Name == name);
            int width = type.EndsWith("16", StringComparison.Ordinal) ? 2 : 1;
            Require(slot.Type == type && slot.Width == width && slot.Address % width == 0 &&
                cpu.ReadMemory(slot.Address) == (expected & 255) &&
                (width == 1 || cpu.ReadMemory(slot.Address + 1) == ((expected >> 8) & 255)),
                $"{name} at {slot.Address}: expected low {width} bytes of {expected} for {type}.");
        }
    }
}
