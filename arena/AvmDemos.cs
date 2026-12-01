using System;
using System.Collections.Generic;

namespace ProjectActuate;

public sealed record AvmDemo(string Name, string Hex, string Description);

public static class AvmDemos
{
    public static IReadOnlyList<AvmDemo> All { get; } = Array.AsReadOnly(new[]
    {
        new AvmDemo("Arithmetic",
            "11 00 07 00 11 01 05 00 20 00 01 24 00 01 01",
            "R0 ends at 60 after addition and multiplication."),
        new AvmDemo("Counting loop",
            "11 00 00 00 11 01 05 00 27 00 37 00 01 42 08 00 01",
            "R0 increments to five and exits via CMP and JNZ."),
        new AvmDemo("Conditional branch",
            "11 00 03 00 11 01 08 00 37 00 01 4B 13 00 11 02 00 00 01 11 02 01 00 01",
            "Signed less-than takes the branch and sets R2 to one."),
        new AvmDemo("Memory round trip",
            "11 00 EF BE 19 00 00 01 17 01 00 01 11 02 01 01 12 03 02 01",
            "Write and load BEEF, then read the high byte by pointer."),
        new AvmDemo("Stack and subroutine",
            "11 00 07 00 50 00 52 0C 00 51 01 01 27 00 53",
            "Preserve seven on the stack, call an increment routine and return."),
        new AvmDemo("Read front range",
            "11 01 30 00 11 02 00 00 70 00 01 02 01",
            "Read port 0030 property zero. R0 is millimetres and R7 is the result code."),
        new AvmDemo("Motor pulse",
            "11 00 01 00 11 01 00 00 11 02 C2 01 71 00 01 02 38 07 07 42 3A 00 11 00 02 00 71 00 01 02 38 07 07 42 3A 00 72 00 00 10 04 00 11 05 F4 01 72 00 00 22 00 04 37 00 05 49 2E 00 01",
            "Run both motors at 45% power for about 500 robot milliseconds."),
        new AvmDemo("Sensor approach",
            "11 01 30 00 11 02 00 00 11 03 20 03 70 00 01 02 38 07 07 42 4F 00 37 00 03 49 4F 00 11 04 01 00 11 05 02 00 11 06 26 02 71 04 02 06 38 07 07 42 4F 00 71 05 02 06 38 07 07 42 4F 00 70 00 01 02 38 07 07 42 4F 00 37 00 03 49 4F 00 40 3C 00 01",
            "From spawn, drive toward the crate until the front sensor reaches 800 mm. An unusable reading ends the run."),
        new AvmDemo("Firmware timed drive",
            "11 00 E8 03 11 01 C2 01 72 10 00 38 07 07 42 24 00 72 18 00 38 07 07 42 24 00 11 06 01 00 37 04 06 41 11 00 01",
            "Submit DriveFor at 45% for one second, then poll its operation ID and halt."),
        new AvmDemo("Stack frame",
            "1A 06 10 05 06 11 01 02 00 22 05 01 1B 05 11 02 34 12 15 05 02 13 03 05 1B 06 01",
            "Save SP, reserve one word on the stack, round-trip 1234h through it, and restore SP."),
        new AvmDemo("Indirect subroutine",
            "11 03 07 00 54 03 01 27 00 53",
            "Call the address in R3, increment R0, and return to HALT."),
        new AvmDemo("Debug motor hold",
            "11 00 01 00 11 01 00 00 11 02 C2 01 71 00 01 02 11 00 02 00 71 00 01 02 40 18 00",
            "Step through both OUTs while frozen, tick the arena to see the drive move, and use Emergency stop."),
        new AvmDemo("Debug firmware hold",
            "11 00 E8 03 11 01 C2 01 72 10 00 40 0B 00",
            "Step SYS to start a one-second DriveFor. Observe its operation ID and elapsed time as you tick or resume."),
        new AvmDemo("Reset and reload",
            "11 00 01 00 18 00 00 00 01",
            "Run to patch address 0000 to HALT. CPU reset keeps that change. Reload restores MOVI."),
    });

    public static bool TryParseHex(string text, out byte[] bytes)
    {
        bytes = [];
        var parsed = new List<byte>();
        int high = -1;
        foreach (char character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                continue;
            }

            int digit = character switch
            {
                >= '0' and <= '9' => character - '0',
                >= 'A' and <= 'F' => character - 'A' + 10,
                >= 'a' and <= 'f' => character - 'a' + 10,
                _ => -1,
            };
            if (digit < 0)
            {
                return false;
            }
            if (high < 0)
            {
                high = digit;
            }
            else
            {
                if (parsed.Count >= 65536)
                {
                    return false;
                }
                parsed.Add((byte)(high * 16 + digit));
                high = -1;
            }
        }

        if (high >= 0 || parsed.Count == 0)
        {
            return false;
        }
        bytes = parsed.ToArray();
        return true;
    }
}
