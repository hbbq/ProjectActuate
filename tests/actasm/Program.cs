using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProjectActuate;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;

try
{
    Checks.Run();
    Console.WriteLine("Standalone ActASM and AVM disassembly tests passed.");
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception);
    return 1;
}
return 0;

internal static class Checks
{
    private static readonly string ExampleRoot = Path.Combine(AppContext.BaseDirectory, "Examples");
    private static readonly string ScratchPath = Path.GetFullPath("test.asm");

    public static void Run()
    {
        CheckInstructionEncoding();
        CheckValuesAndPlacement();
        CheckIncludesAndDebugMap();
        CheckDiagnostics();
        CheckDisassembly();
        CheckProgramImageFormat();
        CheckDemoFixtures();
        CheckExecutionAndCapacity();
    }

    private static void CheckInstructionEncoding()
    {
        string[] instructions =
        [
            "00  NOP",
            "01  HALT",
            "10 00 07  MOV R0,R7",
            "11 07 EF BE  MOVI R7,BEEFh",
            "12 00 07  LDB R0,R7",
            "13 00 07  LDW R0,R7",
            "14 00 07  STB R0,R7",
            "15 00 07  STW R0,R7",
            "16 00 EF BE  LDBA R0,BEEFh",
            "17 00 EF BE  LDWA R0,BEEFh",
            "18 00 EF BE  STBA R0,BEEFh",
            "19 00 EF BE  STWA R0,BEEFh",
            "1A 07  GETSP R7",
            "1B 00  SETSP R0",
            "20 00 07  ADD R0,R7",
            "21 00 07  ADC R0,R7",
            "22 00 07  SUB R0,R7",
            "23 00 07  SBC R0,R7",
            "24 00 07  MUL R0,R7",
            "25 00 07  DIV R0,R7",
            "26 00 07  MOD R0,R7",
            "27 07  INC R7",
            "28 07  DEC R7",
            "29 07  NEG R7",
            "2A 00 07  SDIV R0,R7",
            "2B 00 07  SMOD R0,R7",
            "30 00 07  AND R0,R7",
            "31 00 07  OR R0,R7",
            "32 00 07  XOR R0,R7",
            "33 00 07  SHL R0,R7",
            "34 00 07  SHR R0,R7",
            "35 00 07  SAR R0,R7",
            "36 07  NOT R7",
            "37 00 07  CMP R0,R7",
            "38 00 07  TEST R0,R7",
            "40 EF BE  JMP BEEFh",
            "41 EF BE  JZ BEEFh",
            "42 EF BE  JNZ BEEFh",
            "43 EF BE  JC BEEFh",
            "44 EF BE  JNC BEEFh",
            "45 EF BE  JN BEEFh",
            "46 EF BE  JNN BEEFh",
            "47 EF BE  JV BEEFh",
            "48 EF BE  JNV BEEFh",
            "49 EF BE  JBE BEEFh",
            "4A EF BE  JA BEEFh",
            "4B EF BE  JL BEEFh",
            "4C EF BE  JLE BEEFh",
            "4D EF BE  JG BEEFh",
            "4E EF BE  JGE BEEFh",
            "4F 00  JMPR R0",
            "50 07  PUSH R7",
            "51 00  POP R0",
            "52 EF BE  CALL BEEFh",
            "53  RET",
            "54 07  CALLR R7",
            "70 06 01 07  IN R6,R1,R7",
            "71 00 01 07  OUT R0,R1,R7",
            "72 EF BE  SYS BEEFh",
        ];

        var parsed = instructions.Select(line => line.Split("  ", StringSplitOptions.None)).ToArray();
        byte[][] expected = parsed.Select(parts => ParseHex(parts[0])).ToArray();
        Require(expected.Select(bytes => bytes[0]).SequenceEqual(AvmInstructionSet.Definitions.Select(op => op.Opcode)),
            "Independent expected encodings must cover the entire ISA opcode list.");
        var program = Build(string.Join('\n', parsed.Select(parts => parts[1])));
        Require(program.Memory.Span.SequenceEqual(expected.SelectMany(bytes => bytes).ToArray()),
            "One or more ISA instructions assembled to unexpected bytes.");
        Require(program.Debug is { } map && map.Entries.Count(entry => entry.IsInstruction) == instructions.Length,
            "The assembled listing should map each machine instruction.");

        var disassembled = Disassembler.DecodeRange(program.Memory.Span, 0, program.RequiredSpan);
        Require(disassembled.Count() == instructions.Length && disassembled.All(line => line.Valid),
            "The disassembler should recognize all emitted encodings.");
        var roundTrip = Build(string.Join('\n', disassembled.Select(line => line.Text)));
        Require(roundTrip.Memory.Span.SequenceEqual(program.Memory.Span),
            "Disassembly must reproduce the complete valid instruction stream.");
    }

    private static void CheckValuesAndPlacement()
    {
        const string source = """
            .equ STEP, (1 + 2 * 3)
            .equ FORWARD, later - start
            .entry START
            .org 0003h
            data:
                .byte -128, 0xFF, 0b101, STEP - 1
                .word -32768, FFFFh, later
                .align 8
                .space 2
            .org 32
            start:
                movi r0, -1
                movi r1, FORWARD
                jmp later
            earlier:
                nop
            later:
                jmp earlier
                halt
            """;
        var first = Build(source);
        var second = Build(source);
        ProgramImage image = first;
        Require(image.Entry == 32 && image.IsaMajor == 1 && image.IsaMinor == 1 &&
            image.RequiredSpan == 48 && image.Memory.Length == 48,
            "Image should describe the dense span and independent, case-insensitive entry.");
        Require(image.Memory.Span[..16].SequenceEqual(ParseHex("00 00 00 80 FF 05 06 00 80 FF FF 2C 00 00 00 00")),
            "Data literals, expression precedence, forward references, alignment or endian encoding is wrong.");
        Require(image.Memory.Span[16..32].ToArray().All(number => number == 0),
            "Space and address holes must be zero-filled.");
        Require(image.Memory.Span[32..].SequenceEqual(ParseHex("11 00 FF FF 11 01 0C 00 40 2C 00 00 40 2B 00 01")),
            "Signed MOVI and forward/backward branch labels should encode correctly.");
        Require(image.Memory.Span.SequenceEqual(second.Memory.Span) && image.Debug is { } firstMap &&
            second.Debug is { } secondMap && firstMap.Symbols.SequenceEqual(secondMap.Symbols),
            "Identical source should generate deterministic bytes and symbol values.");

        var options = Build(".org 0x0010\nback: HALT\n.org 4\n.byte -1", includeDebug: false);
        Require(options.Entry == 0x10 && options.RequiredSpan == 0x11 &&
            options.Memory.Span[4] == 255 && options.Debug is null,
            "Out-of-order, non-overlapping placement and optional debug metadata should work.");

        var expressions = Build("""
            .entry 0
            .byte (1 << (1 + 2 * 3)) | ((3 ^ 1) & 7), (-4 >> 1) & 0xFF
            .byte ~(7 % 4), 16 / 4 / 2, 20 - 8 - 3, +(0xA0 ^ 0xF0) >> 4
            """);
        Require(expressions.Entry == 0 && expressions.Memory.Span.SequenceEqual(ParseHex("82 FE FC 02 09 05")),
            "Expressions should honor operator precedence, signed shift, default word interpretation and left associativity.");

        var full = Build(".org 0xFFFF\n.entry last\nlast: HALT");
        Require(full.RequiredSpan == 65536 && full.Entry == ushort.MaxValue && full.Memory.Span[^1] == 1,
            "Placement at the last installed address must support the full address space.");
    }

    private static void CheckIncludesAndDebugMap()
    {
        string root = Path.GetFullPath(Path.Combine("asm-fixture", "root.asm"));
        string child = Path.Combine(Path.GetDirectoryName(root)!, "sub", "inner.inc");
        string nested = Path.Combine(Path.GetDirectoryName(root)!, "number.inc");
        List<string> requests = [];
        string? ReadInclude(string path)
        {
            requests.Add(path);
            if (path == child)
            {
                return ".include \"../number.inc\"\n.equ BASE, NUMBER * 2";
            }
            return path == nested ? ".equ NUMBER, 83h\nrecord: .byte 0xAA" : null;
        }

        string source = ".include \"sub/inner.inc\"\n.entry main\nmain: MOVI R2, BASE ; original comment\nHALT";
        var image = Build(source, root, ReadInclude);
        Require(requests.SequenceEqual([child, nested]), "Include paths should resolve relative to the containing file.");
        Require(image.Entry == 1 && image.Memory.Span.SequenceEqual(ParseHex("AA 11 02 06 01 01")),
            "Included data and constant definitions must be assembled in place.");
        var debug = image.Debug ?? throw new InvalidOperationException("The default build should include debug metadata.");
        Require(debug.Files.Select(file => file.Path).SequenceEqual([root, child, nested]) &&
            debug.Files[1].IncludedFrom == root && debug.Files[1].IncludeLine == 1 &&
            debug.Files[2].IncludedFrom == child && debug.Files[2].IncludeLine == 1,
            "Debug file inventory should retain include relationships and locations.");
        var symbol = debug.Symbols.Single(item => item.Name.Equals("main", StringComparison.OrdinalIgnoreCase));
        Require(symbol.IsLabel && symbol.Value == 1 && symbol.File == root && symbol.Line == 3 && symbol.Column == 1,
            "Label should record its address and source position.");
        var instruction = debug.Entries.Single(entry => entry.Address == 1 && entry.IsInstruction);
        Require(instruction is { File: var file, Line: 3, Column: 7, Length: 4 } && file == root &&
            instruction.Text.Contains("original comment", StringComparison.Ordinal) &&
            instruction.OriginalBytes.Span.SequenceEqual(ParseHex("11 02 06 01")),
            "Instruction mapping should retain exact source and immutable original bytes.");
        var declaration = debug.Entries.Single(entry => entry.Address == 0 && !entry.IsInstruction);
        Require(declaration.File == nested && declaration.Line == 2 && declaration.Length == 1,
            "Debug metadata should include original data addresses.");
    }

    private static void CheckDiagnostics()
    {
        ExpectError("BAD R0\nHALT", 1, "BAD");
        ExpectError("MOV R8,R1\nHALT", 1, "register");
        ExpectError("IN R7,R0,R0\nHALT", 1, "R7");
        ExpectError("MOV R0\nHALT", 1, "operand");
        ExpectError("MOV R0,4\nHALT", 1, "register");
        ExpectError("MOVI R0, 0x10000\nHALT", 1, "range");
        ExpectError("JMP -1\nHALT", 1, "range");
        ExpectError("MOVI R0, 7 + )\nHALT", 1);
        ExpectError("MOVI R0, nowhere\nHALT", 1, "nowhere");
        ExpectError(".equ first, second\n.equ second, first\nMOVI R0, first", null, "cycl", "circular");
        ExpectError("here: NOP\nHERE: HALT", 2, "here");
        ExpectError(".mystery 5\nHALT", 1, "mystery");
        ExpectError(".include \"missing.inc\"\nHALT", 1, "missing.inc");
        ExpectError(".org 3\n.word 0\n.org 4\nHALT", 4, "overlap");
        ExpectError(".org 65535\nMOVI R0, 7", 2, "overflow", "address space", "fit", "beyond");
        ExpectError(".entry -1\nHALT", 1, "entry");
        ExpectError(".entry 63\nHALT", 1, "entry");
        ExpectError(".entry start\n.entry start\nstart: HALT", 2, "entry");
        ExpectError(".byte -129\nHALT", 1, "range");
        ExpectError(".word -32769\nHALT", 1, "range");
        ExpectError(".org 4 / 0\nHALT", 1, "zero");
        ExpectError(".align 0\nHALT", 1, "align");
        ExpectError(".align 3\nHALT", 1, "power of two");
        ExpectError(".org later\nlater: HALT", 1, "layout", "placed", "known");
        ExpectError(".byte 1 << 64", 1, "shift");
        ExpectError(".byte 1 << 63", 1, "64-bit");
        ExpectError(".byte 9223372036854775807 + 1", 1, "64-bit");
        ExpectError(".space -1\nHALT", 1, "range", "space");
        ExpectError(".equ NOTHING, 42", null, "byte", "empty", "no", "entry");
        var nestedFailure = Assembler.Assemble(ScratchPath, ".include \"recursive.inc\"\nHALT",
            path => Path.GetFileName(path) == "recursive.inc" ? ".include \"test.asm\"" : null);
        Require(nestedFailure.Image is null && nestedFailure.Diagnostics.Any(item =>
            Path.GetFileName(item.File) == "recursive.inc" && item.Line == 1 &&
            (item.Message.Contains("cycl", StringComparison.OrdinalIgnoreCase) ||
             item.Message.Contains("circular", StringComparison.OrdinalIgnoreCase))),
            "Circular include needs a source-positioned diagnostic and no executable image.");
    }

    private static void CheckDisassembly()
    {
        byte[] binary = ParseHex("02 11 00 01 00 70 07 00 00 53 11");
        var invalidOpcode = Disassembler.Decode(binary, 0);
        var valid = Disassembler.Decode(binary, 1);
        var operand = Disassembler.Decode(binary, 3);
        var invalidRegister = Disassembler.Decode(binary, 5);
        var truncated = Disassembler.Decode(binary, 10);
        Require(!invalidOpcode.Valid && invalidOpcode.Address == 0 && invalidOpcode.Bytes.Length == 1,
            "Unknown bytes should survive decoding.");
        Require(valid.Valid && valid.Address == 1 && valid.Bytes.Length == 4 &&
            valid.Text.StartsWith("MOVI R0", StringComparison.Ordinal),
            "A known instruction should expose its address, bytes and operands.");
        Require(operand.Valid && operand.Address == 3 && operand.Text == "HALT",
            "Disassembly should work at arbitrary byte addresses, including an operand.");
        Require(!invalidRegister.Valid && !truncated.Valid, "Invalid encodings and truncated instructions must be recognized.");
        var remaining = Disassembler.DecodeRange(binary, 9, 2).ToArray();
        Require(remaining.Length == 2 && remaining[0].Text == "RET" && !remaining[1].Valid &&
            remaining[1].Address == 10, "Range decoding should report a truncated tail and terminate.");
        var bounded = Disassembler.DecodeRange(binary, 1, 3).ToArray();
        Require(bounded.Length > 0 && !bounded[0].Valid && bounded.All(item => item.Address + item.Bytes.Length <= 4),
            "Range decoding should respect the requested upper bound even across a live instruction.");
    }

    private static void CheckProgramImageFormat()
    {
        ProgramImage image = Build(".byte 0xAA\n.org 3\nHALT");
        byte[] file = ProgramImageFile.Encode(image);
        Require(file.AsSpan().SequenceEqual(ParseHex("41 56 4D 49 01 01 01 00 03 00 04 00 00 00 AA 00 00 01")),
            "Image serialization must preserve the stable AVMI header and dense initial RAM.");
        ProgramImage decoded = ProgramImageFile.Decode(file);
        Require(decoded.Entry == image.Entry && decoded.IsaMajor == 1 && decoded.IsaMinor == 1 &&
            decoded.Debug is null && decoded.Memory.Span.SequenceEqual(image.Memory.Span),
            "Encoded images retain their entry, ISA and bytes while debug metadata stays separate.");
        file[^1] = 0xff;
        Require(decoded.Memory.Span[^1] == 1, "Parsed images should own an immutable copy of executable bytes.");

        ExpectBadImage(file[..10]);
        ExpectBadImage(file[..^1]);
        ExpectBadImage([.. file, 0x00]);
        foreach ((int offset, byte invalid) in new (int, byte)[] { (0, 0), (4, 2), (6, 2), (7, 1), (8, 4), (10, 0) })
        {
            byte[] malformed = (byte[])file.Clone();
            malformed[offset] = invalid;
            ExpectBadImage(malformed);
        }
    }

    private static void ExpectBadImage(byte[] binary)
    {
        try
        {
            ProgramImageFile.Decode(binary);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException($"Malformed image was accepted: {Convert.ToHexString(binary)}");
    }

    private static void CheckDemoFixtures()
    {
        var templates = Directory.GetFiles(Path.Combine(ExampleRoot, "demos"), "*.asm");
        Require(AvmDemos.All.Count == 14 && templates.Length == AvmDemos.All.Count,
            "Every original demo must have one converted source.");
        foreach (AvmDemo demo in AvmDemos.All)
        {
            Require(AvmDemos.TryParseHex(demo.Hex, out byte[] expected), $"Malformed reference fixture for {demo.Name}.");
            string filename = demo.Name.ToLowerInvariant().Replace(' ', '-') + ".asm";
            ProgramImage image = BuildExample(Path.Combine("demos", filename));
            Require(image.Entry == 0 && image.Memory.Span.SequenceEqual(expected),
                $"{demo.Name} must preserve the fixture's bytecode and entry address.");
        }

        var abi = BuildExample("checked-motor-pulse.asm").Debug!;
        string[] important = ["PORT_MOTOR_LEFT", "PORT_ENCODER_RIGHT", "PORT_GYRO_YAW",
            "PORT_DISTANCE_REAR", "PORT_CONTACT_FRONT", "PROP_ENCODER_DELTA_WORD3",
            "PROP_ENCODER_RATE", "SYS_CLOCK_EPOCH", "SYS_CANCEL", "STATUS_UNKNOWN_OPERATION",
            "OP_TIMED_OUT"];
        long[] values = [1, 0x11, 0x20, 0x31, 0x40, 7, 8, 1, 0x19, 10, 5];
        for (int i = 0; i < important.Length; i++)
        {
            var constant = abi.Symbols.Single(symbol => symbol.Name == important[i]);
            Require(!constant.IsLabel && constant.Value == values[i],
                $"Reference ABI symbol {important[i]} has the wrong type or value.");
        }
    }

    private static void CheckExecutionAndCapacity()
    {
        ProgramImage arrayProgram = BuildExample("arrays-and-variables.asm");
        var cpu = new AvmCpu(256);
        Require(cpu.LoadImage(arrayProgram.Memory.Span, arrayProgram.Entry) && cpu.PC == 0x40 &&
            cpu.ReadMemory(0) == 7 && cpu.ReadMemory(3) == 255 && cpu.Run(),
            "Loader should copy initialized data and start at the independent entry address.");
        cpu.Execute(400);
        Require(cpu.Status == AvmStatus.Halted && cpu.GetRegister(3) == 10 && cpu.ReadMemory(6) == 10,
            "The physical AVM instruction implementation should sum the array into its RAM variable.");

        cpu.Reset();
        Require(cpu.PC == 0x40 && cpu.ReadMemory(6) == 10 && cpu.TryWriteMemory(0x40, 0x00) &&
            cpu.Decode(0x40).Text == "NOP", "Reset must preserve modified RAM and decode current bytes.");
        Require(cpu.LoadImage(arrayProgram.Memory.Span, arrayProgram.Entry) &&
            cpu.ReadMemory(0x40) == 0x11 && cpu.ReadMemory(6) == 0,
            "Reloading the assembled memory should restore original code and data.");

        Require(cpu.Run(), "The capacity fixture should be running when invalid loading is attempted.");
        var oversized = Build(".org 256\nHALT");
        Require(!cpu.LoadImage(oversized.Memory.Span, oversized.Entry) &&
            !cpu.LoadImage([1], 255) && !cpu.LoadImage([], 0) &&
            cpu.PC == 0x40 && cpu.Status == AvmStatus.Running && cpu.ReadMemory(0) == 7,
            "Failed placement and entry checks must leave CPU state and RAM unchanged.");
    }

    private static ProgramImage BuildExample(string filename)
    {
        string path = Path.Combine(ExampleRoot, filename);
        return Build(File.ReadAllText(path), path, include => File.Exists(include) ? File.ReadAllText(include) : null);
    }

    private static ProgramImage Build(
        string source, string? path = null, Func<string, string?>? include = null, bool includeDebug = true)
    {
        var result = Assembler.Assemble(path ?? ScratchPath, source, include, includeDebug);
        Require(result.Image is not null && result.Diagnostics.Count == 0,
            $"Valid assembly failed for {path ?? ScratchPath}{Environment.NewLine}{string.Join(Environment.NewLine, result.Diagnostics)}");
        return result.Image!;
    }

    private static void ExpectError(string source, int? line, params string[] diagnostics)
    {
        var result = Assembler.Assemble(ScratchPath, source, _ => null);
        Require(result.Image is null && result.Diagnostics.Any(item => item.File == ScratchPath &&
            (line is null || item.Line == line) && item.Column > 0 &&
            (diagnostics.Length == 0 || diagnostics.Any(fragment =>
                item.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase)))),
            $"Missing diagnostic for {source}{Environment.NewLine}{string.Join(Environment.NewLine, result.Diagnostics)}");
    }

    private static byte[] ParseHex(string source) =>
        Convert.FromHexString(source.Replace(" ", "", StringComparison.Ordinal));

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
