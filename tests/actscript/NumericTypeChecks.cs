using ProjectActuate.ActScript;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed record IntegerCase(string Name, int Bytes, int Min, int Max, int Sample);

    private static void CheckIntegerMatrix(ProcessorTarget target)
    {
        IntegerCase[] types = [
            new("int8", 1, -128, 127, -128), new("uint8", 1, 0, 255, 255),
            new("int16", 2, -32768, 32767, -32768), new("uint16", 2, 0, 65535, 65535)
        ];
        string[,] common = {
            { "int16", "int16", "int16", "int32" },
            { "int16", "uint16", "int16", "uint16" },
            { "int16", "int16", "int16", "int32" },
            { "int32", "uint16", "int32", "uint16" }
        };
        for (int i = 0; i < types.Length; i++)
        {
            IntegerCase a = types[i];
            foreach (int value in new[] { a.Min, a.Max, 0, 1, Math.Max(-1, a.Min) }.Distinct())
            {
                string magnitude = Math.Abs(value).ToString("X");
                string hex = (value < 0 ? "-0x" : "0x") + magnitude;
                string binary = (value < 0 ? "-0B" : "0B") + Convert.ToString(Math.Abs(value), 2);
                foreach (string literal in new[] { $"{value}", hex, binary })
                    CheckResultBits(target, $"var r: {a.Name} = {literal}\nmain {{}}", a.Name, value);
            }
            foreach (int value in new[] { a.Min - 1, a.Max + 1 })
                Reject(target, $"{a.Name} out of range {value}", $"var r: {a.Name} = {value}\nmain {{}}",
                    "ACT-CONST-RANGE");

            for (int j = 0; j < types.Length; j++)
            {
                IntegerCase b = types[j];
                string converted = $"var a: {a.Name} = {a.Sample}\nvar r: {b.Name} = 0\n";
                CheckResultBits(target, converted + $"main {{ r = {b.Name}(a) }}", b.Name, a.Sample);
                if (b.Min <= a.Min && a.Max <= b.Max)
                    CheckResultBits(target, converted + "main { r = a }", b.Name, a.Sample);
                else
                    Reject(target, $"implicit {a.Name} to {b.Name}", converted + "main { r = a }", "ACT-TYPE");

                string operands = $"var a: {a.Name} = {a.Sample}\nvar b: {b.Name} = {b.Max}\n";
                string result = common[i, j];
                foreach (char op in new[] { '+', '-' })
                {
                    string source = operands + $"var r: {result} = 0\nmain {{ r = a {op} b }}";
                    var value = Frontend.Bind(source).Assignments.Single().Value;
                    Require(value is HirBinary binary && binary.Type.ToString().Equals(result, StringComparison.OrdinalIgnoreCase)
                        && binary.Left.Type == binary.Type && binary.Right.Type == binary.Type,
                        $"{a.Name} {op} {b.Name}: HIR result or operand promotion differs from the accepted table.");
                    CheckResultBits(target, source, result, op == '+' ? a.Sample + b.Max : a.Sample - b.Max);
                }
            }
        }
        const string nested = """
            var a: int8 = -120
            var b: uint8 = 250
            var r: int16 = 0
            main { r = a - (int8(b) - (b - (a + uint8(-1)))) }
            """;
        var pressure = Build(target, "mixed-spills.act", nested);
        Require(pressure.Report.SpillStores > 0 && pressure.Report.Registers.Contains("R2"),
            "The register/scratch fixture did not exercise a spill and byte normalization.");
        var (cpu, image) = Load(pressure, target);
        StepAndCheckReport(pressure, cpu, image, target);
        CheckWord(cpu, Address(pressure, image, target, "r"), 1, "live mixed-width spill");
        Console.WriteLine("PASS 16 ordered integer type pairs for casts, implicit conversions, +/- and HIR promotion; " +
            "decimal/binary/hexadecimal boundary values at all four storage types.");
    }

    private static void CheckResultBits(ProcessorTarget target, string source, string type, int mathematicalValue)
    {
        var build = Build(target, "numeric.act", source);
        var (cpu, _) = Load(build, target);
        Run(cpu, "numeric result");
        var slot = build.Map.Globals.Single(s => s.Name == "r");
        int width = type == "int32" ? 4 : type.EndsWith("16", StringComparison.Ordinal) ? 2 : 1;
        // Expected bytes come from host mathematical values and the specified little-endian bit layout.
        Require(slot.Type == type && slot.Width == width && slot.Address % Math.Min(width, 2) == 0 &&
            Enumerable.Range(0, width).All(i => cpu.ReadMemory(slot.Address + i) == ((mathematicalValue >> (8 * i)) & 255)),
            $"Expected the low {width} bytes of {mathematicalValue} in {type} r, for:\n{source}");
    }

    private static void CheckNumericGrammarAndBindings(ProcessorTarget target)
    {
        (string source, string type, int expected)[] values = [
            ("var r: uint16 = 0xFF_FF\nmain {}", "uint16", 65535),
            ("var r: int16 = int16(0xFFFF)\nmain {}", "int16", -1),
            ("var r: int16 = 0\nmain { r = int16(65535) }", "int16", -1),
            ("var r: int8 = -0b1000_0000\nmain {}", "int8", -128),
            ("var r: int16 = -0x8000\nmain {}", "int16", -32768),
            ("var r: uint8 = 0\nmain { var x: uint8 = 250; r = uint8(x + 10) }", "uint8", 4),
            ("var x: uint8 = 200\nvar r: int16 = 0\nmain { r = x + 300 }", "int16", 500),
            ("var r: int16 = 0\nmain { r = +\n (09 - (-2)); r --; r++ }", "int16", 11),
            ("var r: uint8 = 8\nmain { r--; r = uint8(r--2) }", "uint8", 9),
            ("var r: uint8 = 1\nmain { r = -r }", "uint8", 255),
            ("var r: int8 = -128\nmain { r = -r }", "int8", -128),
            ("var r: int8 = -128\nmain { r--; r -= 1 }", "int8", 126),
            ("const a: int16 = 5\nconst b = a + 1\nvar r: uint8 = b\nmain { const c = b + 1; r = c }", "uint8", 7),
            ("var r: uint8 = 2 + 3\nmain {}", "uint8", 5),
            ("var r: uint8 = 0\nmain { let b = uint8(255); r += b }", "uint8", 255),
            ("var r: int16 = 0\nmain { var x: int16 = 3; let y = x + 1; x++; r = y - x }", "int16", 0),
            ("var r: int16 = 0\nmain { var x: int16; x = 1; x++; r = x }", "int16", 2),
            ("var r: bool = true\nmain { let t: bool = FaLsE; r = t }", "bool", 0),
            ("const v = int8(255)\nvar r: bool = true\nmain {}", "bool", 1),
            ("var x: int8 = 127\nvar r: int16 = 0\nmain { r = int8(x + 1) + 1 }", "int16", -127),
        ];
        foreach (var (source, type, expected) in values) CheckResultBits(target, source, type, expected);

        (string source, string code)[] errors = [
            ("var r: int16 = 0xFFFF\nmain {}", "ACT-CONST-RANGE"),
            ("const a: uint16 = 65535\nconst b = a + 1\nmain {}", "ACT-CONST-RANGE"),
            ("const r = -uint8(1)\nmain {}", "ACT-CONST-RANGE"),
            ("const x = int8(32767 + 1)\nmain {}", "ACT-CONST-RANGE"),
            ("main { let a = 1; var b: uint8 = a }", "ACT-TYPE"),
            ("main { var b: uint8 = 2 + 3 }", "ACT-TYPE"),
            ("main { const a = 1; a++ }", "ACT-IMMUTABLE"),
            ("main { let a = 1; a += 1 }", "ACT-IMMUTABLE"),
            ("main { var x = 1; const k = x + 1 }", "ACT-NONCONST-INIT"),
            ("const a = b + 1\nconst b = 2\nmain {}", "ACT-NAME"),
            ("const a = b\nconst b = a\nmain {}", "ACT-NAME"),
            ("main { var x: int8; x -= 1 }", "ACT-UNASSIGNED"),
            ("main { var a: uint8 = 5; a += 256 }", "ACT-CONST-RANGE"),
            ("main { var a: bool = true; a++ }", "ACT-TYPE"),
            ("main { var a = int8(true) }", "ACT-TYPE"),
            ("main { var a = bool(2) }", "ACT-TYPE"),
            ("main { var a = -true }", "ACT-TYPE"),
        ];
        foreach (var (source, code) in errors) Reject(target, "numeric binding", source, code);

        string[] invalid = [
            "var a: int16 = 0x_FF", "var a: int16 = 0b102", "var a: int16 = 0X",
            "var a: int16 = 0b", "var a: int16 = 1__2", "var a: int16 = 22_", "var a: int16 = 1u8",
            "var a = 1; a- -", "var a = 1; a++2", "var a = 1; ++a", "var a = 1; a = a++",
            "var a = 1; a\n++", "let a: int16", "const a: int8", "var a = 3m",
        ];
        foreach (string statement in invalid)
        {
            var result = Compiler.Build("invalid.act", $"main {{ {statement} }}", target);
            Require(result.Artifact is null && result.Diagnostics.Any(d => d.Span.Length > 0 && d.Message.Length > 0),
                $"Invalid or deferred syntax lacks a positioned diagnostic: {statement}");
        }
        Console.WriteLine($"PASS {values.Length} additional live numeric cases, {errors.Length} binding " +
            $"diagnostics and {invalid.Length} malformed or deferred source cases.");
    }
}
