using System.Buffers.Binary;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScript;

internal static class PathCosts
{
    // Backend.ReadMap has verified every instruction (including register operands,
    // immediates and branch targets) against the assembled image, and all stores
    // against data slots disjoint from the code. Assume execution from the declared
    // entry without an external edit to code, PC or the running loop counter.
    internal static ResourceReport Analyze(ResourceReport report, LirProgram lir, SymbolMap map,
        ProgramImage image, IReadOnlyDictionary<string, AvmInstructionDefinition> definitions)
    {
        var targets = lir.Labels.ToDictionary(label => label.Name, label => label.InstructionIndex);
        var sites = new LirKernel?[lir.Instructions.Count];
        foreach (var kernel in lir.Kernels)
        {
            ValidateCounter(lir, kernel, targets);
            for (int i = kernel.Start; i < kernel.End; i++)
            {
                if (sites[i] != null) throw new InvalidOperationException("Overlapping arithmetic kernels.");
                if (lir.Instructions[i].Span != kernel.Span)
                    throw new InvalidOperationException("Arithmetic kernel contains an instruction from a different source site.");
                sites[i] = kernel;
            }
        }

        report = report with { Lowering = report.SourceFlow ? "Statement blocks and scalar expressions with static storage."
            : "Low-first 16-bit limbs, private labels and static word temporaries." };
        var tails = new (int Instructions, int Cycles)[lir.Instructions.Count + 1];
        SourceSpan? unknown = null;
        var iterationBounds = new Dictionary<int, ExecutionUpperBound>();
        for (int i = lir.Instructions.Count - 1; i >= 0; i--)
        {
            var op = lir.Instructions[i];
            var tail = op.Opcode == LirOpcode.HALT ? default : tails[i + 1];
            var kernel = sites[i];
            if (op.IsBranch)
            {
                int next = targets[op.Label!];
                var destination = sites[next];
                // A counted latch contributes one JNZ on every pass, including the
                // final fall-through. Resolve its repetitions when we reach Header.
                if (kernel == null || i != kernel.Latch)
                {
                    if (next <= i)
                    {
                        ValidateEdge(kernel, i, destination, next);
                        if (kernel != null) throw new InvalidOperationException("Unexpected back edge inside arithmetic kernel.");
                        unknown = op.Span;
                        // Cut this edge for the local kernel summaries. Discard
                        // the program total unless all source cycles are proved.
                    }
                    ValidateEdge(kernel, i, destination, next);
                    var taken = tails[next];
                    tail = op.Opcode == LirOpcode.JMP ? taken :
                        (Math.Max(tail.Instructions, taken.Instructions), Math.Max(tail.Cycles, taken.Cycles));
                }
            }
            tails[i] = (1 + tail.Instructions, definitions[op.Opcode.ToString()].Cycles + tail.Cycles);
            if (kernel != null && kernel.Header == i)
            {
                // All body paths rejoin at the decrement and have the same continuation.
                // Remove the suffix once, bound each pass, then restore the suffix once.
                var suffix = tails[kernel.Latch + 1];
                var pass = new ExecutionUpperBound(tails[i].Instructions - suffix.Instructions, tails[i].Cycles - suffix.Cycles);
                iterationBounds.Add(i, pass);
                int width = kernel.Type.ByteWidth() * 8;
                tails[i] = (checked(suffix.Instructions + width * pass.Instructions), checked(suffix.Cycles + width * pass.Cycles));
            }
        }

        var bound = new ExecutionUpperBound(tails[0].Instructions, tails[0].Cycles);
        if (unknown != null)
        {
            bool hasTerminal = lir.Instructions.Any(op=>op.Opcode == LirOpcode.HALT || op.MayFault);
            report = report with { UnavailableBound = new(hasTerminal ? "Source back edge without a validated iteration bound" :
                "No reachable HALT or fault site, execution continues indefinitely",unknown) };
        }
        if (lir.Kernels.Count == 0) return report with { ForwardPathBound = unknown == null ? bound : null };

        var addresses = map.Ranges.Where(r => r.Kind == "instruction").Select(r => r.Address).Append(image.RequiredSpan).ToArray();
        var scratch = map.Ranges.Where(r => r.Kind == "temporary").SelectMany(r => Enumerable.Range(r.Address, r.Length)).ToHashSet();
        var resources = new List<KernelResources>(lir.Kernels.Count);
        foreach (var kernel in lir.Kernels)
        {
            int start = addresses[kernel.Start], end = addresses[kernel.End];
            var siteBound = new ExecutionUpperBound(tails[kernel.Start].Instructions - tails[kernel.End].Instructions,
                tails[kernel.Start].Cycles - tails[kernel.End].Cycles);
            var referenced = new HashSet<int>();
            for (int i = kernel.Start; i < kernel.End; i++)
            {
                int bytes = lir.Instructions[i].Opcode switch {
                    LirOpcode.LDWA or LirOpcode.STWA => 2,
                    LirOpcode.LDBA or LirOpcode.STBA => 1,
                    _ => 0
                };
                if (bytes == 0) continue;
                int address = BinaryPrimitives.ReadUInt16LittleEndian(image.Memory.Span.Slice(addresses[i] + 2, 2));
                for (int b = 0; b < bytes; b++)
                    if (scratch.Contains(address + b)) referenced.Add(address + b);
            }
            resources.Add(new(kernel.Operator, kernel.Type.Spelling(), kernel.Span, start, addresses[kernel.Header],
                addresses[kernel.Latch], end, kernel.Type.ByteWidth() * 8, end - start, kernel.End - kernel.Start,
                referenced.Count, iterationBounds[kernel.Header], siteBound));
        }
        return report with
        {
            Lowering = "Bounded inline wide arithmetic with low-first limbs and static word temporaries.",
            BoundedPathBound = unknown == null ? bound : null,
            Kernels = resources.AsReadOnly()
        };
    }

    private static void ValidateCounter(LirProgram lir, LirKernel k, Dictionary<string, int> targets)
    {
        if (k.Start < 0 || k.Start >= k.Header || k.Header >= k.Latch - 1 || k.Latch >= k.End ||
            k.End > lir.Instructions.Count || k.Type.ByteWidth() is not (4 or 8) || k.Operator is not ("*" or "/" or "mod"))
            throw new InvalidOperationException("Invalid bounded arithmetic kernel range or type.");
        var init = lir.Instructions[k.Header - 1];
        var dec = lir.Instructions[k.Latch - 1];
        var branch = lir.Instructions[k.Latch];
        if (init.Opcode != LirOpcode.MOVI || init.Immediate != k.Type.ByteWidth() * 8 ||
            dec.Opcode != LirOpcode.DEC || dec.Register != init.Register ||
            branch.Opcode != LirOpcode.JNZ || targets[branch.Label!] != k.Header)
            throw new InvalidOperationException("Loop lacks its width initializer, decrement or exact latch target.");
        var counter = (WordRegisters)(1 << init.Register);
        for (int i = k.Header; i < k.Latch - 1; i++)
        {
            var op = lir.Instructions[i];
            if ((op.Writes & counter) != 0 || op.MayFault || op.Opcode == LirOpcode.HALT)
                throw new InvalidOperationException("Loop body may replace its counter or terminate before the latch.");
        }
    }

    private static void ValidateEdge(LirKernel? from, int at, LirKernel? to, int next)
    {
        // Every complete site has a single continuation (End). Header is reachable
        // only from its initializer and its latch. DEC must immediately set JNZ's flags.
        if (from != to && (to != null && next != to.Start || from != null && next != from.End))
            throw new InvalidOperationException("Branch crosses an arithmetic kernel boundary.");
        bool fromBody = from != null && from.Header <= at && at <= from.Latch;
        bool toBody = to != null && to.Header <= next && next <= to.Latch;
        if (fromBody != toBody || toBody && next == to!.Latch)
            throw new InvalidOperationException("Branch bypasses the arithmetic loop initializer, decrement or latch.");
    }
}
