using System.Buffers.Binary;
using System.Security.Cryptography;
using ProjectActuate.ActAsm;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private partial class ProcessorExecutionChecks(ProcessorTarget processor, bool detailed = false, bool arithmetic = false)
    {
        protected readonly ProcessorTarget target = processor;
        protected readonly List<string> _rows = [];
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        private const string Header =
            "fixture,terminal,entry,terminalPC,staticInstructions,retired,cycles,codeBytes,payloadBytes,avmiBytes," +
            "staticScratchBytes,accessedScratchBytes,stackHighWaterBytes";

        internal void WriteMeasurements(string? path)
        {
            if (path == null) return;
            File.WriteAllText(path, FormatMeasurements());
        }

        protected void CheckBaseline(string name, string hash)
        {
            byte[] baseline = File.ReadAllBytes(Path.Combine(FixtureDirectory, name));
            Require(Convert.ToHexStringLower(SHA256.HashData(baseline)) == hash &&
                System.Text.Encoding.UTF8.GetBytes(FormatMeasurements()).AsSpan().SequenceEqual(baseline),
                $"{name}: measured results differ from the owner-accepted baseline.");
        }

        private string FormatMeasurements()
        {
            string columns = detailed
                ? ",targetBytes,globalBytes,localBytes,paddingBytes,freeBytes,registers,straightLineInstructions,straightLineCycles,upperBoundInstructions,upperBoundCycles,avmiSha256"
                : "";
            if (arithmetic)
                columns += ",kernelOperators,kernelTypes,siteCodeBytes,siteStaticInstructions,siteStaticScratchBytes,siteAccessedScratchBytes,loopIterationBounds,observedIterations,siteBoundInstructions,siteBoundCycles,siteRetired,siteCycles";
            return Header + columns + "\n" + string.Join('\n', _rows) + "\n";
        }

        protected (CompiledProgram Build, AvmCpu Cpu) Execute(string id, string source, int? faultStart = null,
            string? skipped = null, CompiledProgram? existing = null, Func<AvmCpu, bool>? inject = null,
            ProcessorTarget? executionTarget = null, Action<int>? observePc = null)
        {
            Require(_ids.Add(id) && !id.Contains(','), $"Duplicate or invalid measurement ID {id}.");
            var machineTarget = executionTarget ?? target;
            var build = existing ?? Build(machineTarget, id + ".act", source);
            var (cpu, image) = Load(build, machineTarget);
            if (inject != null) Require(inject(cpu), $"{id}: could not supply fixture input at paused entry.");
            var assembly = Assembler.Assemble("independent.asm", build.Assembly, includeDebug: true);
            Require(assembly.Diagnostics.Count == 0 && assembly.Image?.Debug != null &&
                ProgramImageFile.Encode(assembly.Image).SequenceEqual(build.Avmi), $"{id}: independent reassembly differs.");
            var map = build.Map.Ranges.Where(r => r.Kind == "instruction").ToDictionary(r => r.Address);
            var scratch = build.Map.Ranges.Where(r => r.Kind == "temporary")
                .SelectMany(r => Enumerable.Range(r.Address, r.Length)).ToHashSet();
            var visited = new HashSet<int>();
            var usedScratch = new HashSet<int>();
            var skippedSites = new List<int>();
            var registersUsed = new HashSet<string>();
            int cursor = 0;
            bool branching = false, mayFault = false;
            foreach (var range in build.Map.Ranges)
            {
                var listing = assembly.Image!.Debug!.FindAt(range.Address);
                Require(range.Address == cursor && listing?.Line == range.AssemblyLine &&
                    range.Length == listing.Length && listing.IsInstruction == (range.Kind == "instruction"),
                    $"{id}: assembly lines, layout and source map disagree.");
                cursor += range.Length;
                if (range.Kind != "instruction") continue;
                var instruction = cpu.Decode((ushort)range.Address);
                Require(instruction.Valid && instruction.Length == range.Length && range.Source is { Length: > 0 },
                    $"{id}: invalid mapped instruction at {range.Address}.");
                var format = instruction.Definition!.OperandFormat;
                if (format is AvmOperandFormat.Register or AvmOperandFormat.RegisterPair or AvmOperandFormat.RegisterWord)
                    registersUsed.Add($"R{image.Memory.Span[range.Address + 1]}");
                if (format == AvmOperandFormat.RegisterPair)
                    registersUsed.Add($"R{image.Memory.Span[range.Address + 2]}");
                string opcode = instruction.Definition!.Name;
                if (opcode.StartsWith('J'))
                {
                    branching = true;
                    int destination = BinaryPrimitives.ReadUInt16LittleEndian(image.Memory.Span.Slice(range.Address + 1, 2));
                    Require(map.ContainsKey(destination), $"{id}: {opcode} targets data or a partial instruction.");
                }
                if (IsDivide(opcode))
                {
                    mayFault = true;
                    var span = range.Source!;
                    if (skipped != null && source.Substring(span.Start, span.Length) == skipped)
                        skippedSites.Add(range.Address);
                }
            }
            var report = build.Report;
            var sites = arithmetic ? report.Kernels ?? [] : [];
            var traces = sites.Select(k => new KernelTrace(k)).ToArray();
            var sitesByPc = new Dictionary<int, KernelTrace>();
            foreach (var t in traces)
                foreach (int pc in map.Keys.Where(pc => pc >= t.Site.Start && pc < t.Site.End))
                    sitesByPc.Add(pc, t);
            if (sites.Count > 0) ValidateArithmeticLayout(id, build, source, image, cpu, map.Keys, sites);
            if (report.ForwardPathBound is { } bound)
                CheckForwardBound(id, cpu, image, map.Keys, bound);
            Require(cursor == image.RequiredSpan && report.Entry == image.Entry && report.InitialImageBytes == cursor &&
                report.FileBytes == build.Avmi.Length && build.Avmi.Length == cursor + 14 &&
                report.CodeBytes == map.Values.Sum(r => r.Length) && report.StaticInstructionCount == map.Count &&
                report.HasControlFlow == branching && report.MayFault == mayFault &&
                registersUsed.SetEquals(report.Registers) &&
                cursor == report.GlobalBytes + report.LocalBytes + report.PaddingBytes + report.TemporaryBytes + report.CodeBytes &&
                report.TemporaryBytes == scratch.Count && report.FreeBytes == machineTarget.RamBytes - machineTarget.ReservedTopBytes -
                    machineTarget.StackBudgetBytes - cursor, $"{id}: incorrect static resource declarations.");

            int instructionCount = 0, cycles = 0, minSp = cpu.SP, initialSp = cpu.SP;
            int stepLimit = arithmetic ? 500_000 : 4096;
            while (cpu.Status == AvmStatus.Paused && instructionCount < stepLimit)
            {
                int pc = cpu.PC;
                observePc?.Invoke(pc);
                Require(map.ContainsKey(pc), $"{id}: PC {pc} outside mapped code.");
                visited.Add(pc);
                var op = cpu.Decode(cpu.PC);
                string opcode = op.Definition!.Name;
                sitesByPc.TryGetValue(pc, out var trace);
                if (trace != null && pc == trace.Site.Header) trace.Iterations++;
                if (opcode is "LDBA" or "STBA" or "LDWA" or "STWA")
                {
                    int address = BinaryPrimitives.ReadUInt16LittleEndian(image.Memory.Span.Slice(pc + 2, 2));
                    int width = opcode is "LDWA" or "STWA" ? 2 : 1;
                    for (int i = address; i < address + width; i++)
                        if (scratch.Contains(i))
                        {
                            usedScratch.Add(i);
                            trace?.Touched.Add(i);
                        }
                }

                if (IsDivide(opcode) && faultStart.HasValue)
                {
                    var span = map[pc].Source!;
                    var registers = Enumerable.Range(0, AvmCpu.RegisterCount).Select(cpu.GetRegister).ToArray();
                    var ram = Enumerable.Range(0, cpu.MemorySize).Select(cpu.ReadMemory).ToArray();
                    int sp = cpu.SP;
                    var flags = cpu.Flags;
                    if (!cpu.Step())
                    {
                        Require(cpu.Fault?.Code == AvmFaultCode.DivisionByZero && cpu.Fault.PC == pc &&
                            cpu.PC == pc && cpu.SP == sp && cpu.Flags == flags && span.Start == faultStart &&
                            registers.SequenceEqual(Enumerable.Range(0, AvmCpu.RegisterCount).Select(cpu.GetRegister)) &&
                            ram.SequenceEqual(Enumerable.Range(0, cpu.MemorySize).Select(cpu.ReadMemory)),
                            $"{id}: wrong fault, source operator or failing instruction modified machine state.");
                        break;
                    }
                }
                else Require(cpu.Step(), $"{id}: unexpected fault at {pc:X4}: {cpu.Fault}.");
                cycles += op.Cycles;
                instructionCount++;
                if (trace != null)
                {
                    trace.Retired++;
                    trace.Cycles += op.Cycles;
                }
                minSp = Math.Min(minSp, cpu.SP);
            }
            string terminal = faultStart.HasValue ? "DivisionByZero" : "HALT";
            Require(cpu.Status == (faultStart.HasValue ? AvmStatus.Faulted : AvmStatus.Halted) &&
                cpu.Instructions == (ulong)instructionCount && cpu.Cycles == (ulong)cycles &&
                initialSp - minSp == report.StackBytes && report.StackBytes == 0,
                $"{id}: bounded execution, retirement, charged cycles or stack differs ({cpu.Status}).");
            Require(skipped == null || skippedSites.Count > 0 && skippedSites.All(pc => !visited.Contains(pc)),
                $"{id}: skipped RHS division missing from image or executed.");
            if (branching || mayFault)
                Require(report.Cycles == null && report.Instructions == null, $"{id}: path-dependent cost claimed exact.");
            else
                Require(report.Cycles == cycles && report.Instructions == instructionCount, $"{id}: wrong single-path cost.");
            string row = FormattableString.Invariant(
                $"{id},{terminal},{image.Entry},{cpu.PC},{map.Count},{instructionCount},{cycles},{report.CodeBytes},{cursor},{build.Avmi.Length},{scratch.Count},{usedScratch.Count},{initialSp - minSp}");
            if (detailed)
            {
                string hash = Convert.ToHexStringLower(SHA256.HashData(build.Avmi));
                int? upperInstructions = report.BoundedPathBound?.Instructions ?? report.ForwardPathBound?.Instructions ?? report.Instructions;
                int? upperCycles = report.BoundedPathBound?.Cycles ?? report.ForwardPathBound?.Cycles ?? report.Cycles;
                Require((!upperInstructions.HasValue || instructionCount <= upperInstructions) &&
                    (!upperCycles.HasValue || cycles <= upperCycles), $"{id}: execution exceeded the reported path bound.");
                row += FormattableString.Invariant(
                    $",{machineTarget.RamBytes},{report.GlobalBytes},{report.LocalBytes},{report.PaddingBytes},{report.FreeBytes},{string.Join("/", report.Registers)},{report.Instructions},{report.Cycles},{upperInstructions},{upperCycles},{hash}");
            }
            if (arithmetic)
            {
                foreach (var t in traces)
                    Require((t.Iterations == 0 || t.Iterations == t.Site.Iterations) && t.Touched.Count <= t.Site.ScratchBytes &&
                        t.Retired <= t.Site.SiteUpperBound.Instructions && t.Cycles <= t.Site.SiteUpperBound.Cycles,
                        $"{id}: kernel iterations, scratch or path charges exceeded emission claims.");
                string Column(Func<KernelTrace, object> select) => string.Join("|", traces.Select(select));
                row += $",{Column(t => t.Site.Operator)},{Column(t => t.Site.Type)},{Column(t => t.Site.CodeBytes)},{Column(t => t.Site.StaticInstructions)}" +
                    $",{Column(t => t.Site.ScratchBytes)},{Column(t => t.Touched.Count)},{Column(t => t.Site.Iterations)},{Column(t => t.Iterations)}" +
                    $",{Column(t => t.Site.SiteUpperBound.Instructions)},{Column(t => t.Site.SiteUpperBound.Cycles)},{Column(t => t.Retired)},{Column(t => t.Cycles)}";
            }
            _rows.Add(row);
            return (build, cpu);
        }

        private static bool IsDivide(string opcode) => opcode is "DIV" or "SDIV" or "MOD" or "SMOD";

        // Accumulate longest distances from entry, using the reassembled bytes and ISA decoder.
        // Each candidate predecessor affects its successors independently of other branches.
        private static void CheckForwardBound(string id, AvmCpu cpu, ProgramImage image,
            IEnumerable<int> addresses, ExecutionUpperBound expected)
        {
            var distances = new Dictionary<int, (int Instructions, int Cycles)> { [image.Entry] = (0, 0) };
            int maxInstructions = 0, maxCycles = 0;
            foreach (int pc in addresses.Order())
            {
                if (!distances.TryGetValue(pc, out var previous)) continue;
                var op = cpu.Decode((ushort)pc);
                string name = op.Definition!.Name;
                int count = previous.Instructions + 1, cost = previous.Cycles + op.Cycles;
                if (name == "HALT")
                {
                    maxInstructions = Math.Max(maxInstructions, count);
                    maxCycles = Math.Max(maxCycles, cost);
                    continue;
                }
                if (name != "JMP") Visit(pc + op.Length);
                if (name.StartsWith('J'))
                    Visit(BinaryPrimitives.ReadUInt16LittleEndian(image.Memory.Span.Slice(pc + 1, 2)));

                void Visit(int next)
                {
                    Require(next > pc, $"{id}: claimed a forward-only bound for a backward edge.");
                    var old = distances.GetValueOrDefault(next);
                    distances[next] = (Math.Max(old.Instructions, count), Math.Max(old.Cycles, cost));
                }
            }
            Require(maxInstructions > 0 && maxInstructions == expected.Instructions && maxCycles == expected.Cycles,
                $"{id}: independent HALT path maxima {maxInstructions}/{maxCycles} disagree with {expected}.");
        }
    }
}
