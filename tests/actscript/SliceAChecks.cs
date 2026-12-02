using System.Security.Cryptography;
using System.Text.Json;
using ProjectActuate.ActAsm;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private static void CheckSliceA(ProcessorTarget target)
    {
        using var catalog = ReadJson("numeric-reference-cases.json");
        var cases = catalog.RootElement.GetProperty("cases").EnumerateArray()
            .Where(item => Text(item, "slice") == "A").ToArray();
        Require(cases.Select(test => Text(test, "id")).SequenceEqual(
            Enumerable.Range(1, 15).Select(i => $"N72-{i:00}")), "The approved Slice A catalog is incomplete.");
        var codes = new Dictionary<string, string>
        {
            ["N72-01"] = "ACT-CONST-RANGE", ["N72-04"] = "ACT-TYPE", ["N72-05"] = "ACT-TYPE",
            ["N72-08"] = "ACT-CONST-RANGE", ["N72-09"] = "ACT-IMMUTABLE",
            ["N72-10"] = "ACT-NONCONST-INIT", ["N72-13"] = "ACT-UNASSIGNED", ["N72-14"] = "ACT-TYPE"
        };
        foreach (var test in cases)
        {
            string id = Text(test, "id"), source = Text(test, "source");
            var expect = test.GetProperty("expect");
            if (Text(expect, "status") == "diagnostic")
            {
                var error = Reject(target, id, source, codes[id]);
                string fragment = Text(expect, "at");
                int start = source.LastIndexOf(fragment, StringComparison.Ordinal);
                Require(start >= 0 && error.Span.Start < start + fragment.Length &&
                    error.Span.Start + error.Span.Length > start, $"{id}: diagnostic missed '{fragment}'.");
                Console.WriteLine($"{id}: {error.Code} at {error.Span.Line},{error.Span.Column}.");
                continue;
            }

            var build = Build(target, id + ".act", source);
            var (cpu, image) = Load(build, target);
            if (expect.TryGetProperty("initial", out var initial)) CheckCatalogRam(initial, build, cpu);
            if (expect.TryGetProperty("noRamSlot", out var omitted))
                foreach (var name in omitted.EnumerateArray())
                    Require(!build.Map.Globals.Any(g => g.Name == name.GetString()) &&
                        !build.Map.Ranges.Any(r => r.Owner == name.GetString()), $"{id}: const occupies RAM.");
            StepAndCheckReport(build, cpu, image, target);
            var live = expect.GetProperty("live");
            string bytes = string.Join(", ", CheckCatalogRam(live, build, cpu));
            Console.WriteLine($"{id}: {bytes}; entry {image.Entry:X4}, HALT PC {cpu.PC:X4}, " +
                $"code/image/AVMI {build.Report.CodeBytes}/{image.RequiredSpan}/{build.Avmi.Length}, " +
                $"retired {cpu.Instructions}, cycles {cpu.Cycles}.");
        }
        CheckStorageAndBool(target);
        CheckIntegerMatrix(target);
        CheckNumericGrammarAndBindings(target);
        CheckConstantBudget(target);
        CheckByteCapacity(target);
    }

    private static string[] CheckCatalogRam(JsonElement observations, CompiledProgram build, AvmCpu cpu)
    {
        var values = new List<string>();
        foreach (var observation in observations.EnumerateArray())
        {
            var slot = build.Map.Globals.Single(s => s.Name == Text(observation, "symbol"));
            byte[] expected = Convert.FromHexString(Text(observation, "bytes").Replace(" ", ""));
            Require(slot.Type == Text(observation, "type") && slot.Width == expected.Length &&
                slot.Address % Math.Min(2, slot.Width) == 0 && slot.Address + slot.Width <= build.Report.Entry,
                $"{slot.Name}: declared type, width or alignment differs from fixture.");
            byte[] actual = Enumerable.Range(slot.Address, slot.Width).Select(cpu.ReadMemory).ToArray();
            Require(actual.SequenceEqual(expected), $"{slot.Name}: live {Convert.ToHexString(actual)} " +
                $"at {slot.Address:X4}, expected {Convert.ToHexString(expected)}.");
            values.Add($"{slot.Name}@{slot.Address:X4}={Convert.ToHexString(actual)}");
        }
        return values.ToArray();
    }

    // Measure the executed path on a reloaded AVMI independently of the compiler's LIR counters.
    private static void StepAndCheckReport(CompiledProgram build, AvmCpu cpu, ProgramImage image,
        ProcessorTarget target, bool printListing = false)
    {
        var report = build.Report;
        var independent = Assembler.Assemble("oracle.asm", build.Assembly, includeDebug: true);
        Require(independent.Diagnostics.Count == 0 && independent.Image?.Debug is not null &&
            ProgramImageFile.Encode(independent.Image).SequenceEqual(build.Avmi), "Reassembly changed numeric image.");
        int cursor = 0;
        foreach (var range in build.Map.Ranges)
        {
            var entry = independent.Image!.Debug!.FindAt(range.Address);
            Require(range.Address == cursor && range.Length > 0 && entry?.Line == range.AssemblyLine &&
                entry.Length == range.Length && entry.IsInstruction == (range.Kind == "instruction"),
                $"Numeric map disagrees with assembled listing at {cursor:X4}.");
            cursor += range.Length;
        }
        int MappedBytes(string kind) => build.Map.Ranges.Where(r => r.Kind == kind).Sum(r => r.Length);
        Require(cursor == image.RequiredSpan && report.GlobalBytes == MappedBytes("global") &&
            report.LocalBytes == MappedBytes("local") && report.PaddingBytes == MappedBytes("padding") &&
            report.TemporaryBytes == MappedBytes("temporary") && report.CodeBytes == MappedBytes("instruction") &&
            report.Entry == image.Entry && report.InitialImageBytes == cursor &&
            report.FileBytes == build.Avmi.Length && report.FileBytes == cursor + 14 &&
            report.FreeBytes == target.RamBytes - target.ReservedTopBytes - target.StackBudgetBytes - cursor,
            "Numeric resource report disagrees with the assembled artifact.");

        int decodedCycles = 0, codeBytes = 0, initialSp = cpu.SP, minSp = cpu.SP;
        var decodedRegisters = new HashSet<string>();
        WordRegisters written = WordRegisters.None;
        AvmFlags definedFlags = AvmFlags.None;
        while (cpu.Status == AvmStatus.Paused && cpu.Instructions < 4096)
        {
            int pc = cpu.PC;
            var decode = cpu.Decode(cpu.PC);
            Require(decode.Valid && pc == image.Entry + codeBytes, $"Unexpected instruction or path at {pc:X4}.");
            var op = build.Lir.Instructions[(int)cpu.Instructions];
            var format = decode.Definition!.OperandFormat;
            if (format is AvmOperandFormat.Register or AvmOperandFormat.RegisterPair or AvmOperandFormat.RegisterWord)
                decodedRegisters.Add($"R{image.Memory.Span[pc + 1]}");
            if (format == AvmOperandFormat.RegisterPair)
                decodedRegisters.Add($"R{image.Memory.Span[pc + 2]}");
            Require((op.Reads & ~written) == 0 && (op.ReadFlags & ~definedFlags) == 0 &&
                (op.Opcode != LirOpcode.SBC || op.ReadFlags == AvmFlags.Carry),
                $"Numeric LIR lost a register or carry dependency at {pc:X4}.");
            definedFlags |= op.WrittenFlags;
            written |= op.Writes;
            if (printListing)
                Console.WriteLine($"  {pc:X4} {Convert.ToHexString(image.Memory.Span.Slice(pc, decode.Length)),-8} {decode.Text}");
            decodedCycles += decode.Cycles;
            codeBytes += decode.Length;
            Require(cpu.Step(), $"Step failed at {pc:X4}.");
            minSp = Math.Min(minSp, cpu.SP);
        }
        Require(cpu.Status == AvmStatus.Halted && cpu.Fault is null && codeBytes == report.CodeBytes &&
            report.Instructions == (int)cpu.Instructions && cpu.Cycles == (ulong)decodedCycles &&
            decodedCycles == report.Cycles && initialSp - minSp == report.StackBytes && report.StackBytes == 0 &&
            decodedRegisters.SetEquals(report.Registers),
            "Numeric execution counters, stack or termination differ from the resource report.");
    }

    internal const string StorageSource = """
        const bias: uint8 = 0b0000_0001
        var before: uint8 = 0xA5
        var word: uint16 = 0x1234
        var raw: bool = false
        var copied: bool = false
        var s: int8 = -0x80
        var result: int16 = 0
        var after: uint8 = 0x5A
        main {
            let t: int16 = s
            result = t + bias
            copied = raw
        }
        """;

    private static void CheckStorageAndBool(ProcessorTarget target)
    {
        Reject(target with { Protection = "Hardened" }, "unimplemented bool protection profile",
            StorageSource, "ACT-TARGET");
        var build = Build(target, "storage.act", StorageSource);
        var (cpu, image) = Load(build, target);
        var slots = build.Map.Globals.ToDictionary(g => g.Name);
        Require(slots["before"].Address == 0 && slots["word"].Address == 2 && slots["raw"].Address == 4 &&
            slots["copied"].Address == 5 && slots["s"].Address == 6 && slots["result"].Address == 8 &&
            slots["after"].Address == 10 && build.Report.GlobalBytes == 9 && build.Report.LocalBytes == 2 &&
            build.Report.PaddingBytes == 3 && build.Report.TemporaryBytes == 0 && image.Entry == 14,
            "Byte slots, word alignment or local padding differ from the independent layout.");
        for (int b = 0; b < 256; b++)
        {
            Require(cpu.LoadImage(image.Memory.Span, image.Entry) && cpu.TryWriteMemory(4, (byte)b),
                "Could not inject a raw bool at paused entry.");
            if (b == 2) StepAndCheckReport(build, cpu, image, target, printListing: true);
            else Run(cpu, "bool load/store");
            Require(cpu.ReadMemory(4) == b && cpu.ReadMemory(5) == (b == 0 ? 0 : 1) &&
                cpu.ReadMemory(0) == 0xA5 && cpu.ReadMemory(10) == 0x5A &&
                cpu.ReadMemory(2) == 0x34 && cpu.ReadMemory(3) == 0x12 && cpu.ReadMemory(6) == 0x80,
                $"Raw bool {b:X2}, canonical copy, or an adjacent slot changed unexpectedly.");
            CheckWord(cpu, 8, -127, "sign extension in mixed storage");
            if (b == 2)
            {
                var r = build.Report;
                Require(Convert.ToHexStringLower(SHA256.HashData(build.Avmi)) ==
                    "6f7569d96fb7fb9aa3a9415b24fa5ea040c96419512a3511e212783f3ccfdc42" &&
                    r.CodeBytes == 49 && image.RequiredSpan == 63 && build.Avmi.Length == 77 &&
                    cpu.Instructions == 15 && cpu.Cycles == 21,
                    "Mixed storage image or measured path differs from the accepted Slice A baseline.");
                Console.WriteLine($"Storage fixture: raw {cpu.ReadMemory(4):X2}, copy {cpu.ReadMemory(5):X2}, " +
                    $"result {cpu.ReadMemory(8):X2} {cpu.ReadMemory(9):X2}; entry {image.Entry:X4}, HALT PC {cpu.PC:X4}, " +
                    $"code {r.CodeBytes}, globals {r.GlobalBytes}, locals {r.LocalBytes}, temp {r.TemporaryBytes}, " +
                    $"padding {r.PaddingBytes}, image {image.RequiredSpan}, AVMI {build.Avmi.Length}, free {r.FreeBytes}, " +
                    $"retired {cpu.Instructions}, cycles {cpu.Cycles}, stack {r.StackBytes}, regs {string.Join("/", r.Registers)}, " +
                    $"SHA256 {Convert.ToHexStringLower(SHA256.HashData(build.Avmi))}.");
                cpu.Reset();
                Require(cpu.ReadMemory(4) == 2 && cpu.ReadMemory(5) == 1, "Reset lost raw or normalized byte.");
            }
        }
        Require(cpu.LoadImage(image.Memory.Span, image.Entry) && cpu.ReadMemory(4) == 0 && cpu.ReadMemory(5) == 0 &&
            cpu.ReadMemory(8) == 0 && cpu.ReadMemory(9) == 0, "Program reload did not restore initial bytes.");
        Console.WriteLine("PASS all 256 raw bool bytes through typed copy, canonical writes, isolated slots, padding, sign extension and reload.");
    }

    private static void CheckConstantBudget(ProcessorTarget target)
    {
        // Each read of z contributes one node even though z's initializer has three.
        // 32,768 leaves + 32,767 binary nodes + one unary node = 65,536.
        string sum = string.Join('+', Enumerable.Repeat("z", 32768));
        string prefix = "const z = 1 - 1\n";
        string exact = prefix + "const a = +(" + sum + ")\nconst b = +(" + sum + ")\nvar r: int16 = a + b\nmain {}";
        var build = Build(target, "constant-limit.act", exact);
        var (cpu, image) = Load(build, target);
        Run(cpu, "two exactly-at-budget initializers");
        CheckWord(cpu, Address(build, image, target, "r"), 0, "constant budget");
        var over = Reject(target, "one over the node budget", prefix + "const a = z + (" + sum + ")\nmain {}",
            "ACT-CONST-LIMIT");
        Require(over.Message.Contains("65536") || over.Message.Contains("65,536"),
            "Required evaluator exhaustion diagnostic must identify its limit.");
        Console.WriteLine("PASS 65,536 evaluated nodes in each of two initializers, explicit diagnostic on node 65,537.");
    }

    private static void CheckByteCapacity(ProcessorTarget target)
    {
        string declarations = string.Join('\n', Enumerable.Range(0, 253).Select(i => $"var b{i}: bool = false"));
        var build = Build(target, "capacity.act", declarations + "\nmain {}");
        var (cpu, image) = Load(build, target);
        Require(image.Entry == 253 && image.RequiredSpan == 254 && build.Report.FreeBytes == 0,
            "253 individual byte globals plus HALT must fill the processor target exactly.");
        Run(cpu, "exact target capacity");
        Reject(target, "one byte over target", declarations + "\nvar extra: uint8 = 1\nmain {}", "ACT-TARGET-FIT");
        Console.WriteLine("PASS exact fit with entry 253, 254 image bytes and zero free; adding one byte rejects.");
    }
}
