using System;
using System.Linq;
using ProjectActuate.Avm;
using static ProjectActuate.AvmTests.Checks;

namespace ProjectActuate.AvmTests;

internal static class ProcessorChecks
{
    internal static void Run()
    {
        CheckDecodeSpace();
        CheckBudgetsAndDebugger();
        CheckLoadAndReset();
    }

    private static void CheckDecodeSpace()
    {
        Require(AvmInstructionSet.MajorVersion == 1 && AvmInstructionSet.MinorVersion == 1,
            "The public instruction table must report ISA 1.1.");
        byte[] opcodes =
        [
            0x00, 0x01,
            0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b,
            0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2a, 0x2b,
            0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38,
            0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4a, 0x4b, 0x4c, 0x4d, 0x4e, 0x4f,
            0x50, 0x51, 0x52, 0x53, 0x54, 0x70, 0x71, 0x72,
        ];
        Require(AvmInstructionSet.Definitions.Select(definition => definition.Opcode).SequenceEqual(opcodes),
            "The public instruction table does not match the v1.1 opcode space.");

        var cpu = new AvmCpu(256);
        for (int opcode = 0; opcode <= byte.MaxValue; opcode++)
        {
            Require(cpu.LoadProgram([(byte)opcode, 0, 0, 0]), "Test opcode fixture did not load.");
            var decoded = cpu.Decode(0);
            bool defined = opcodes.Contains((byte)opcode);
            Require(decoded.Valid == defined && cpu.Cycles == 0 && cpu.PC == 0 && cpu.Fault is null,
                $"Decode changed state or misidentified opcode 0x{opcode:X2}.");
            if (!defined)
            {
                Require(!cpu.Step() && cpu.Fault?.Code == AvmFaultCode.InvalidOpcode && cpu.Cycles == 0,
                    $"Undefined opcode 0x{opcode:X2} did not trap atomically.");
                continue;
            }

            var spec = AvmInstructionSet.Find((byte)opcode)!;
            int registerCount = spec.OperandFormat switch
            {
                AvmOperandFormat.Register or AvmOperandFormat.RegisterWord => 1,
                AvmOperandFormat.RegisterPair => 2,
                AvmOperandFormat.RegisterTriple => 3,
                _ => 0,
            };
            for (int operand = 1; operand <= registerCount; operand++)
            {
                Require(cpu.LoadProgram([(byte)opcode, 0, 0, 0]) && cpu.TryWriteMemory(operand, 8),
                    "Invalid register fixture did not load.");
                Require(!cpu.Decode(0).Valid && !cpu.Step() && cpu.Fault?.Code == AvmFaultCode.InvalidRegister &&
                    cpu.Cycles == 0 && cpu.PC == 0,
                    $"Register operand {operand} of {spec.Name} should reject index 8 without retiring.");
            }

            if (spec.Length > 1)
            {
                ushort address = (ushort)(cpu.MemorySize - spec.Length + 1);
                var truncated = new byte[spec.Length - 1];
                truncated[0] = (byte)opcode;
                Require(cpu.LoadProgram(truncated, address) && !cpu.Decode(address).Valid && !cpu.Step() &&
                    cpu.Fault?.Code == AvmFaultCode.TruncatedInstruction && cpu.Cycles == 0 && cpu.PC == address,
                    $"A {spec.Name} instruction missing its final byte should fail before reading operands.");
            }
        }
    }

    private static void CheckBudgetsAndDebugger()
    {
        var cpu = new AvmCpu(256);
        Require(cpu.LoadProgram([0x11, 0, 7, 0, 0x24, 0, 1, 0x18, 0, 0x80, 0, 1]) &&
            cpu.TrySetRegister(1, 3) && cpu.Execute(20) == 0 && cpu.Run(),
            "Run must be explicit, with no instruction execution while paused.");
        Require(cpu.Execute(2) == 1 && cpu.Cycles == 1 && cpu.PC == 4 && cpu.Execute(2) == 0 &&
            cpu.Cycles == 1 && cpu.PC == 4,
            "An instruction must not retire until its full cycle cost is funded.");
        Require(!cpu.Step() && !cpu.TrySetRegister(0, 0) && !cpu.TrySetPC(0) &&
            !cpu.TrySetSP(0) && !cpu.TryWriteMemory(4, 0),
            "Developer edits and single-step require a paused processor.");
        Require(cpu.Execute(3) == 1 && cpu.GetRegister(0) == 21 && cpu.Cycles == 4 && cpu.PC == 7,
            "Multiply must use three cycles and retire once.");
        cpu.Pause();
        Require(cpu.Step() && cpu.ReadMemory(0x80) == 21 && cpu.Cycles == 6 &&
            cpu.Status == AvmStatus.Paused && cpu.Step() && cpu.Status == AvmStatus.Halted &&
            cpu.Cycles == 7 && !cpu.Run() && !cpu.Step(),
            "Single-step should retire exactly one instruction, including HALT.");

        Require(cpu.LoadProgram([0x40, 0, 0]) && cpu.Run() && cpu.Execute(100, 8) == 8 &&
            cpu.Cycles == 8 && cpu.Instructions == 8 && cpu.PC == 0 && cpu.Status == AvmStatus.Running,
            "A tight infinite loop must honor the instruction budget.");
    }

    private static void CheckLoadAndReset()
    {
        var cpu = new AvmCpu(256);
        Require(cpu.LoadProgram([0x00, 0x01], 40) && cpu.TrySetRegister(4, 12) &&
            cpu.TrySetSP(136) && cpu.TryWriteMemory(100, 15) && cpu.Step(),
            "Nonzero-entry reset fixture did not initialize.");
        Require(!cpu.TrySetSP(137) && !cpu.TrySetSP(256) && !cpu.TrySetPC(256) &&
            !cpu.TrySetRegister(-1, 0) && !cpu.TrySetRegister(8, 0) &&
            !cpu.TryWriteMemory(-1, 0) && !cpu.TryWriteMemory(256, 0),
            "Out-of-range debug edits must be rejected.");
        Require(!cpu.LoadProgram([]) && !cpu.LoadProgram([1, 0], 255) &&
            cpu.PC == 41 && cpu.Cycles == 1 && cpu.GetRegister(4) == 12 && cpu.ReadMemory(100) == 15,
            "Loading an invalid image should preserve previous program and state.");

        cpu.Reset();
        Require(cpu.Status == AvmStatus.Paused && cpu.Fault is null && cpu.PC == 40 && cpu.SP == 254 &&
            cpu.Flags == AvmFlags.None && cpu.GetRegister(4) == 0 && cpu.Instructions == 0 &&
            cpu.Cycles == 0 && cpu.ReadMemory(100) == 15,
            "Reset should restore the entry and CPU state while preserving RAM.");
        Require(cpu.LoadProgram([1]) && cpu.PC == 0 && cpu.ReadMemory(100) == 0 &&
            cpu.ReadMemory(41) == 0 && cpu.ReadMemory(0) == 1,
            "A successful load should replace the RAM image and entry.");
    }
}
