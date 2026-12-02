using System.Numerics;
using ProjectActuate.ActAsm;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class FlowChecks(ProcessorTarget target, string? evidencePath)
    {
        private readonly Dictionary<int, int> _visits = [];
        private readonly List<string> _evidence = [];
        private readonly Dictionary<string, byte[]> _listings = [];
        private readonly List<int> _pcs = [];
        private void Record(object row)
        {
            if (evidencePath != null) _evidence.Add(System.Text.Json.JsonSerializer.Serialize(row));
        }

        private AvmCpu? _lastCpu;
        private int _runs, _diagnostics;
        internal void Check()
        {
            Values();
            Loops();
            Iterations();
            Matches();
            Labels();
            CliChecks.ReassembleFlow(_listings);
            if (evidencePath != null) File.WriteAllText(evidencePath, string.Join('\n', _evidence) + "\n");
            Console.WriteLine($"PASS control flow: {_runs} serialized runs and {_diagnostics} diagnostic variants.");
        }

        private void Bad(string id, string source, string code, string token)
        {
            var diagnostic = Reject(target, id, source, code);
            Require(source.Substring(diagnostic.Span.Start, diagnostic.Span.Length) == token,
                $"{id}: misplaced {diagnostic}");
            if (code is "ACT-SHADOW" or "ACT-MATCH-OVERLAP" or "ACT-GOTO-BARRIER" or "ACT-GOTO-SCOPE" or "ACT-IMMUTABLE")
                Require(diagnostic.Related != null && diagnostic.Related.Start != diagnostic.Span.Start, id + " related span");
            if (code == "ACT-MATCH-OVERLAP") Require(diagnostic.Span.Start > diagnostic.Related!.Start, id + " second conflicting pattern");
            Record(new { id, source, expected = code, token, diagnostic });
            _diagnostics++;
        }

        private CompiledProgram RunCase(string id, string source, string results, string inputs = "",
            string terminal = "falloff", int limit = 100000, string? inferred = null)
        {
            var small = new ProcessorTarget(256, 2, 0);
            var attempt = Compiler.Build(id + ".act", source, small);
            if (attempt.Artifact == null) Require(attempt.Diagnostics.Single().Code == "ACT-TARGET-FIT", id + " small target");
            var machine = attempt.Artifact != null ? small : target;
            var build = Build(machine, id + ".act", source);
            _listings.TryAdd(build.Assembly, build.Avmi);
            var (cpu, image) = Load(build, machine);
            var assembled = Assembler.Assemble("independent.asm", build.Assembly);
            Require(assembled.Image != null && ProgramImageFile.Encode(assembled.Image).SequenceEqual(build.Avmi), id);
            foreach (var (name, value) in Fields(inputs))
            {
                var sym = build.Map.Globals.Single(s => s.Name == name);
                for (int i = 0; i < sym.Width; i++)
                    Require(cpu.TryWriteMemory(sym.Address + i, (byte)((value >> (8 * i)) & 255)), id);
            }
            _visits.Clear();
            _pcs.Clear();
            var decoded = build.Map.Ranges.Where(r => r.Kind == "instruction").ToDictionary(r => r.Address, r => cpu.Decode((ushort)r.Address));
            var scratch = build.Map.Ranges.Where(r => r.Kind == "temporary").SelectMany(r => Enumerable.Range(r.Address, r.Length)).ToHashSet();
            HashSet<int> touched = [];
            var edges = new Dictionary<(int From, int To), int>();
            var sp = cpu.SP;
            ulong retired = 0, cycles = 0;
            int pc = image.Entry;
            int steps = 0;
            while (steps < limit && cpu.Status == AvmStatus.Paused)
            {
                pc = cpu.PC;
                _visits[pc] = _visits.GetValueOrDefault(pc) + 1;
                _pcs.Add(pc);
                var op = decoded[pc];
                if (op.Definition!.Name is "LDWA" or "STWA" or "LDBA" or "STBA")
                {
                    int address = image.Memory.Span[pc + 2] + 256 * image.Memory.Span[pc + 3];
                    if (scratch.Contains(address)) touched.Add(address);
                    if (op.Definition.Name is "LDWA" or "STWA" && scratch.Contains(address + 1)) touched.Add(address + 1);
                }
                if (cpu.Step())
                {
                    retired++;
                    cycles += (ulong)op.Cycles;
                    if (op.Definition.Name.StartsWith('J'))
                    {
                        var edge = (pc, (int)cpu.PC);
                        edges[edge] = edges.GetValueOrDefault(edge) + 1;
                    }
                }
                Require(cpu.SP == sp, id + " SP");
                steps++;
            }
            _lastCpu = cpu;
            var loc = build.Map.Ranges.Single(range => range.Address == pc);
            if (terminal == "prefix") Require(cpu.Status == AvmStatus.Paused && steps == limit, id);
            else if (terminal.StartsWith("fault "))
                Require(cpu.Fault?.Code == AvmFaultCode.DivisionByZero && cpu.Fault.PC == pc && cpu.PC == pc && loc.Source != null &&
                    source.Substring(loc.Source.Start, loc.Source.Length) == terminal[6..], id);
            else Require(cpu.Status == AvmStatus.Halted && loc.Owner == terminal, $"{id}: expected {terminal}, got {loc.Owner} {cpu.Status}");
            foreach (var (name, value) in Fields(results))
            {
                var sym = build.Map.Globals.Single(s => s.Name == name);
                for (int i = 0; i < sym.Width; i++)
                    Require(cpu.ReadMemory(sym.Address + i) == (byte)((value >> (8 * i)) & 255), $"{id}: wrong {name} byte {i}");
            }
            if (inferred != null)
            {
                var parts = inferred.Split('=');
                Require(Frontend.Bind(source).Symbols.Single(s => s.Name == parts[0]).Type.Spelling() == parts[1], id);
            }
            var b = build.Report.BoundedPathBound ?? build.Report.ForwardPathBound;
            Require(b == null || cpu.Instructions <= (ulong)b.Instructions && cpu.Cycles <= (ulong)b.Cycles, id);
            Require(build.Report.StackBytes == 0 && image.RequiredSpan + 14 == build.Avmi.Length, id);
            if (build.Report.CountedPathBound is { } counted)
                Require(cpu.Instructions <= BigInteger.Parse(counted.Instructions) && cpu.Cycles <= BigInteger.Parse(counted.Cycles), id);
            var report = build.Report;
            Require(retired == cpu.Instructions && cycles == cpu.Cycles &&
                decoded.Count == report.StaticInstructionCount && decoded.Values.Sum(d => d.Length) == report.CodeBytes &&
                report.GlobalBytes + report.LocalBytes + report.TemporaryBytes + report.PaddingBytes == image.Entry &&
                report.FreeBytes + image.RequiredSpan + report.ReservedTopBytes + report.StackBudgetBytes == machine.RamBytes, id + " decoded accounting");
            Record(new
            {
                id,
                source,
                inputs,
                expected = results,
                inferred,
                terminal,
                pc,
                status = cpu.Status.ToString(),
                span = loc.Source,
                imageHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(build.Avmi)),
                entry = image.Entry,
                machine.RamBytes,
                machine.ReservedTopBytes,
                retired,
                cycles,
                report.StaticInstructionCount,
                report.CodeBytes,
                report.GlobalBytes,
                report.LocalBytes,
                report.HiddenLocalBytes,
                report.TemporaryBytes,
                report.PaddingBytes,
                report.FreeBytes,
                report.FileBytes,
                report.StackBytes,
                accessedScratch = touched.Count,
                report.ForwardPathBound,
                report.BoundedPathBound,
                report.CountedPathBound,
                report.IterationBounds,
                report.UnavailableBound,
                ram = build.Map.Globals.Select(g => new { g.Name, g.Type, g.Address, bytes = Convert.ToHexString(Enumerable.Range(g.Address, g.Width).Select(cpu.ReadMemory).ToArray()) }),
                machineExcerpt = id == "D8" || id == "C6" || id == "F1" ? (id == "D8" ? _pcs.TakeLast(7) : _pcs.Take(7))
                    .Select(at => new { pc = at, bytes = Convert.ToHexString(image.Memory.Span.Slice(at, decoded[at].Length)), op = decoded[at].Text }).ToArray() : null,
                transfers = edges.OrderBy(e => e.Key.From).ThenBy(e => e.Key.To).Select(e => new
                {
                    from = e.Key.From,
                    to = e.Key.To,
                    op = decoded[e.Key.From].Text,
                    visits = e.Value
                }),
                blocks = build.Map.ControlTargets.Where(t => t.FlowRole != null).Select(t => new { t.Label, t.FlowRole, t.Address, t.Source, visitsAtPc = _visits.GetValueOrDefault(t.Address) }),
                kernels = report.Kernels?.Select(k => new { k.Operator, k.Type, k.Header, k.Iterations, observed = _visits.GetValueOrDefault(k.Header), k.SiteUpperBound })
            });
            _runs++;
            Console.WriteLine($"{id} {inputs} -> {results} {terminal} code/data/file {build.Report.CodeBytes}/{image.Entry}/{build.Avmi.Length} pc {pc} steps/cycles {cpu.Instructions}/{cpu.Cycles}");
            return build;
        }

        private string[] GlobalReads(CompiledProgram build)
        {
            var instructions = build.Map.Ranges.Where(r => r.Kind == "instruction").ToArray();
            var reads = build.Lir.Instructions.Select((op, i) => (op, i)).Where(x => x.op.Opcode is LirOpcode.LDWA or LirOpcode.LDBA)
                .Select(x => (pc: instructions[x.i].Address, global: build.Map.Globals.FirstOrDefault(g => g.Label == x.op.Label)))
                .Where(x => x.global != null).ToDictionary(x => x.pc, x => x.global!.Name);
            return _pcs.Where(reads.ContainsKey).Select(pc => reads[pc]).ToArray();
        }

        private static IEnumerable<(string, BigInteger)> Fields(string fields)
        {
            foreach (var field in fields.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = field.Split('=');
                yield return (pair[0], BigInteger.Parse(pair[1]));
            }
        }

        private void Loops()
        {
            Bad("C1-zero", G + "main { var x: int16; while g { x = 7; break }; r = x }", "ACT-UNASSIGNED", "x");
            RunCase("C1-post", G + "main { var x: int16; repeat { x = 7 } until true; r = x }", "r=7");
            RunCase("C1-zero", G + "main { while g { r++ } }", "r=0");
            Bad("C1-break", G + "main { var x: int16; repeat { break if g; x = 7 } until true; r = x }", "ACT-UNASSIGNED", "x");
            Bad("C2-kill", G + "main { loop { var x: int16; if g { x = 3; continue }; r = x; break } }", "ACT-UNASSIGNED", "x");
            RunCase("C2-init", G + "main { repeat { var x = 1; x++; r += x } until r >= 6 }", "r=6");
            const string outer = G + "main { outer: repeat { r++; loop { continue outer if r < 3; break }; r += 10 } until r >= 2 }";
            RunCase("C3-continue", outer, "r=2"); RunCase("C3-break", outer.Replace("continue outer", "break outer"), "r=1");
            Bad("C4-after", G + "main { while g { break }; continue }", "ACT-LOOP-TARGET", "continue");
            Bad("C4-unknown", "main { loop { break absent } }", "ACT-LOOP-TARGET", "absent");
            Bad("C4-completed", "main { outer: loop { break }; break outer }", "ACT-LOOP-TARGET", "outer");
            Bad("C4-duplicate", "main { outer: loop { OUTER: loop {} } }", "ACT-SHADOW", "OUTER");
            Bad("C4-post-scope", "main { repeat { let b = true } until b }", "ACT-NAME", "b");
            Bad("C4-type", "main { loop { break if 1 } }", "ACT-TYPE", "1");
            var forever = RunCase("C5", G + "main { r = 7; loop {}; r = 99 }", "r=7", terminal: "prefix", limit: 1000);
            var cpu = _lastCpu!;
            for (int i = 0; i < 1000; i++) Require(cpu.Step(), "C5 second window terminated");
            Require(cpu.Status == AvmStatus.Paused && cpu.Instructions == 2000 &&
                forever.Report.UnavailableBound != null && forever.Report.ForwardPathBound == null, "C5 completion bound");
            const string gcd = "var a: uint32 = 1071; var b: uint32 = 462; var gcd: uint32 = 0; var trips: uint16 = 0; " +
                "main { while b != 0 { let next = a mod b; a = b; b = next; trips++ }; gcd = a }";
            var algorithm = RunCase("C6", gcd, "a=21 gcd=21 b=0 trips=3", inferred: "next=uint32");
            Require(_visits.GetValueOrDefault(algorithm.Report.Kernels!.Single().Header) == 96, "GCD remainder passes");
            RunCase("C6-zero", gcd, "a=1071 gcd=1071 b=0 trips=0", "b=0");
            Require(!_visits.ContainsKey(algorithm.Report.Kernels!.Single().Start), "GCD skipped kernel");
            Require(algorithm.Report.UnavailableBound != null && algorithm.Report.Kernels!.Single().Iterations == 32 &&
                algorithm.Report.BoundedPathBound == null, "C6 kernel versus program proof");
        }

        private const string G = "var g: bool = false; var h: bool = false; var r: int16 = 0; ";
        private void Values()
        {
            const string b1 = G + "main { let x = if g { uint8(255) } else { 1 }; r = 2 * if h { 3 } else { 4 } + int16(x) }";
            foreach (var (g, h, r) in new[] { (1, 1, 261), (1, 0, 263), (0, 1, 7), (0, 0, 9) })
                RunCase("B1", b1, $"r={r}", $"g={g} h={h}", inferred: "x=uint8");
            const string b2 = G + "var w: int32 = 0; main { w = if g { int16(-1) } else { uint16(65535) } }";
            RunCase("B2", b2, "w=-1", "g=1"); RunCase("B2", b2, "w=65535");
            foreach (var arms in new[] { "if g { true } else { 1 }", "if g { int64(1) } else { uint64(1) }" })
                Bad("B2-join", G + "main { let x = " + arms + " }", "ACT-TYPE", arms);
            Bad("B2-else", G + "main { r = if g { 1 } }", "ACT-SYNTAX", "}");
            const string b3 = G + "var w: uint64 = 99; main { r = 7; w = uint64(65536) * 2 + if g { uint64(7) / uint64(0) } else { uint64(3) } }";
            var wide = RunCase("B3", b3, "w=131075 r=7");
            var product = wide.Report.Kernels!.Single(k => k.Operator == "*");
            var division = wide.Report.Kernels!.Single(k => k.Operator == "/");
            Require(_visits.GetValueOrDefault(product.Header) == 64 && !_visits.ContainsKey(division.Start), "B3 selected path");
            RunCase("B3", b3, "w=99 r=7", "g=1", "fault /");
            Require(_visits.GetValueOrDefault(product.Header) == 64 && !_visits.ContainsKey(division.Header), "B3 fault before division passes");
            RunCase("B4", G + "const k = if true { 4 } else { 1 / 0 }; main { r = k }", "r=4", inferred: "k=int16");
            Bad("B4-eligibility", G + "const k = if true { 4 } else { r }; main {}", "ACT-NONCONST-INIT", "r");
            Bad("B4-selected", G + "const k = if false { 4 } else { 1 / 0 }; main {}", "ACT-CONST-DIVZERO", "/");
            Bad("B4-dead-name", G+"const k=if true { 4 } else { missing }; main {}", "ACT-NAME","missing");
            Bad("B4-dead-type", G+"const k=if true { 4 } else { 1 + false }; main {}", "ACT-TYPE","false");
            Bad("B4-overflow", G+"const k=if false { 4 } else { 32767 + 1 }; main {}", "ACT-CONST-RANGE","+");
            RunCase("B4-skipped-overflow", G+"const k=if true { 4 } else { 32767 + 1 }; main { r=k }", "r=4");
            RunCase("B-intermediate", G+"var w:int32=0; main { w=if g { int16(32767)+1 } else { int32(7) } }","w=-32768","g=1");
            const string b5 = G + "var den: int16 = 0; main { r = if g and (den != 0) { 12 / den } else if h { 6 } else { 3 } }";
            var skipped = RunCase("B5", b5, "r=6", "g=1 h=1");
            var divide = skipped.Map.Ranges.Where(r => r.Source?.Start == b5.IndexOf('/')).ToArray();
            Require(divide.Length > 0 && divide.All(r=>!_visits.ContainsKey(r.Address)), "B5 skipped division");
            var selected = RunCase("B5", b5, "r=4", "g=1 den=3");
            Require(!GlobalReads(selected).Contains("h"), "B5 read skipped guard");
            RunCase("B5", b5, "r=3");
        }
    }
}
