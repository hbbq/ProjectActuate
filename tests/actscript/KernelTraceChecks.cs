using System.Buffers.Binary;
using ProjectActuate.ActAsm;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private partial class ProcessorExecutionChecks
    {
        private sealed class KernelTrace(KernelResources site)
        {
            public KernelResources Site { get; } = site;
            public int Iterations, Retired, Cycles;
            public HashSet<int> Touched { get; } = [];
        }

        private readonly HashSet<CompiledProgram> _checkedKernels = new(ReferenceEqualityComparer.Instance);

        private void ValidateArithmeticLayout(string id, CompiledProgram build, string source, ProgramImage image,
            AvmCpu cpu, IEnumerable<int> addresses, IReadOnlyList<KernelResources> sites)
        {
            if (!_checkedKernels.Add(build)) return;
            var report = build.Report;
            Require(report.ForwardPathBound == null && report.BoundedPathBound != null,
                $"{id}: kernel needs a bounded-loop proof.");
            int[] pcs = addresses.Order().ToArray();
            var decoded = pcs.ToDictionary(pc => pc, pc => cpu.Decode((ushort)pc));
            int BranchTarget(int pc) => BinaryPrimitives.ReadUInt16LittleEndian(image.Memory.Span.Slice(pc + 1, 2));
            var scratch = build.Map.Ranges.Where(r => r.Kind == "temporary")
                .SelectMany(r => Enumerable.Range(r.Address, r.Length)).ToHashSet();
            var byLatch = sites.ToDictionary(s => s.Latch);
            foreach (var s in sites)
            {
                var span = source.AsSpan(s.Source.Start, s.Source.Length);
                Require(span.Equals(s.Operator, StringComparison.OrdinalIgnoreCase) ||
                    span.Equals(s.Operator + "=", StringComparison.OrdinalIgnoreCase), $"{id}: wrong source for {s.Operator}.");
                var sitePcs = pcs.Where(pc => pc >= s.Start && pc < s.End).ToArray();
                var data = new HashSet<int>();
                foreach (int pc in sitePcs)
                {
                    var name = decoded[pc].Definition!.Name;
                    if (name is "LDBA" or "LDWA" or "STBA" or "STWA")
                    {
                        int addr = BinaryPrimitives.ReadUInt16LittleEndian(image.Memory.Span.Slice(pc + 2, 2));
                        data.UnionWith(Enumerable.Range(addr, name is "LDWA" or "STWA" ? 2 : 1).Where(scratch.Contains));
                    }
                    Require(name is not ("SYS" or "CALL" or "RET" or "PUSH" or "POP"), $"{id}: {name} in arithmetic site.");
                }
                Require(s.Start <= s.Header && s.Header < s.Latch && s.Latch < s.End &&
                    s.Iterations == (s.Type.EndsWith("32", StringComparison.Ordinal) ? 32 : 64) &&
                    decoded[s.Latch].Definition!.Name == "JNZ" && BranchTarget(s.Latch) == s.Header &&
                    sitePcs.Length == s.StaticInstructions && sitePcs.Sum(pc => decoded[pc].Length) == s.CodeBytes &&
                    data.Count == s.ScratchBytes, $"{id}: assembled site disagrees with reported resources.");
            }

            // Unroll each fixed-trip loop into a forward graph. Recompute the full
            // program, each individual site, and a single pass from the decoded bytes.
            void CheckBound(int start, int end, bool repeat, ExecutionUpperBound expected)
            {
                var expanded = new List<int>();
                foreach (int pc in pcs.Where(pc => pc >= start && pc < end))
                {
                    expanded.Add(pc);
                    if (!repeat || !byLatch.TryGetValue(pc, out var loop)) continue;
                    var body = pcs.Where(x => x >= loop.Header && x <= loop.Latch).ToArray();
                    for (int pass = 1; pass < loop.Iterations; pass++) expanded.AddRange(body);
                }
                expanded.Add(end);
                var occurrences = expanded.Select((pc, i) => (pc, i)).ToLookup(x => x.pc, x => x.i)
                    .ToDictionary(g => g.Key, g => g.ToArray());
                var instructions = new int[expanded.Count];
                var cycles = new int[expanded.Count];
                Array.Fill(instructions, -1);
                instructions[0] = 0;
                for (int i = 0; i < expanded.Count - 1; i++)
                {
                    if (instructions[i] < 0) continue;
                    int pc = expanded[i];
                    var op = decoded[pc];
                    string name = op.Definition!.Name;
                    int retired = instructions[i] + 1, charged = cycles[i] + op.Cycles;
                    if (byLatch.ContainsKey(pc))
                    {
                        // Each virtual copy ends in the next pass, or the real exit.
                        Visit(i + 1);
                        continue;
                    }
                    if (name == "HALT") Visit(expanded.Count - 1);
                    else if (name != "JMP") Visit(i + 1);
                    if (name.StartsWith('J'))
                    {
                        int targetPc = BranchTarget(pc);
                        Require(targetPc > pc && targetPc <= end, $"{id}: unexpected loop edge at {pc}.");
                        var targets = occurrences[targetPc];
                        int insertion = Array.BinarySearch(targets, i + 1);
                        Visit(targets[insertion < 0 ? ~insertion : insertion]);
                    }
                    void Visit(int next)
                    {
                        instructions[next] = Math.Max(instructions[next], retired);
                        cycles[next] = Math.Max(cycles[next], charged);
                    }
                }
                Require(instructions[^1] == expected.Instructions && cycles[^1] == expected.Cycles,
                    $"{id}: independent path bound {instructions[^1]}/{cycles[^1]} disagrees with {expected} for [{start},{end}).");
            }
            CheckBound(image.Entry, image.RequiredSpan, true, report.BoundedPathBound!);
            foreach (var s in sites)
            {
                CheckBound(s.Start, s.End, true, s.SiteUpperBound);
                CheckBound(s.Header, s.Latch + decoded[s.Latch].Length, false, s.IterationUpperBound);
            }
        }
    }
}
