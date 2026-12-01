using System;
using System.Buffers.Binary;

namespace ProjectActuate.Avm;

public static partial class AvmInstructionSet
{
    internal readonly record struct Operands(
        AvmInstructionDefinition Definition, int First, int Second, int Third, ushort Word);

    /// <summary>Decode one instruction from the current bytes at an arbitrary 16-bit address.</summary>
    public static AvmDecodedInstruction Decode(ReadOnlySpan<byte> memory, int address)
    {
        if ((uint)address >= AvmCpu.AddressSpaceSize)
        {
            return new(false, "Address is outside the 16-bit address space.", 0, 0, null);
        }

        if (!TryDecode(memory, (ushort)address, out Operands operands, out AvmFault? fault))
        {
            return new(false, fault!.Message, 0, 0, null);
        }

        var definition = operands.Definition;
        string text = definition.OperandFormat switch
        {
            AvmOperandFormat.None => definition.Name,
            AvmOperandFormat.Register => $"{definition.Name} R{operands.First}",
            AvmOperandFormat.RegisterPair => $"{definition.Name} R{operands.First}, R{operands.Second}",
            AvmOperandFormat.RegisterTriple => $"{definition.Name} R{operands.First}, R{operands.Second}, R{operands.Third}",
            AvmOperandFormat.Word => $"{definition.Name} 0x{operands.Word:X4}",
            _ => $"{definition.Name} R{operands.First}, 0x{operands.Word:X4}",
        };
        return new(true, text, definition.Length, definition.Cycles, definition);
    }

    internal static bool TryDecode(ReadOnlySpan<byte> memory, ushort address, out Operands operands, out AvmFault? fault)
    {
        operands = default;
        if (address >= memory.Length)
        {
            fault = new(AvmFaultCode.InstructionOutOfRange, address, "The program counter is outside installed memory.");
            return false;
        }

        byte opcode = memory[address];
        var definition = Find(opcode);
        if (definition is null)
        {
            fault = new(AvmFaultCode.InvalidOpcode, address, $"Invalid opcode 0x{opcode:X2}.");
            return false;
        }

        if (definition.Length > Math.Min(memory.Length, AvmCpu.AddressSpaceSize) - address)
        {
            fault = new(AvmFaultCode.TruncatedInstruction, address, $"{definition.Name} extends past installed memory.");
            return false;
        }

        var format = definition.OperandFormat;
        int registerCount = format switch
        {
            AvmOperandFormat.Register or AvmOperandFormat.RegisterWord => 1,
            AvmOperandFormat.RegisterPair => 2,
            AvmOperandFormat.RegisterTriple => 3,
            _ => 0,
        };
        int first = registerCount >= 1 ? memory[address + 1] : 0;
        int second = registerCount >= 2 ? memory[address + 2] : 0;
        int third = registerCount == 3 ? memory[address + 3] : 0;
        if (first >= AvmCpu.RegisterCount || second >= AvmCpu.RegisterCount || third >= AvmCpu.RegisterCount ||
            (opcode == (byte)AvmOpcode.In && first == AvmCpu.StatusRegister))
        {
            string message = opcode == (byte)AvmOpcode.In && first == AvmCpu.StatusRegister
                ? "IN must use R0 through R6 as its destination. R7 receives the status."
                : $"{definition.Name} contains an invalid register operand.";
            fault = new(AvmFaultCode.InvalidRegister, address, message);
            return false;
        }

        ushort word = format switch
        {
            AvmOperandFormat.Word => BinaryPrimitives.ReadUInt16LittleEndian(memory[(address + 1)..]),
            AvmOperandFormat.RegisterWord => BinaryPrimitives.ReadUInt16LittleEndian(memory[(address + 2)..]),
            _ => 0,
        };
        operands = new(definition, first, second, third, word);
        fault = null;
        return true;
    }
}
