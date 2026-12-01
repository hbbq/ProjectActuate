using System;

namespace ProjectActuate.Avm;

[Flags]
public enum AvmFlags
{
    None = 0, Zero = 1, Carry = 2, Negative = 4, Overflow = 8,
}

public enum AvmStatus
{
    Paused, Running, Halted, Faulted,
}

public enum AvmFaultCode
{
    InstructionOutOfRange, InvalidOpcode, TruncatedInstruction, InvalidRegister, MemoryOutOfRange,
    JumpOutOfRange, StackOverflow, StackUnderflow, DivisionByZero, HostError, InvalidStackPointer,
}

public sealed record AvmFault(AvmFaultCode Code, ushort PC, string Message);

/// <summary>Non-blocking external device access. Status zero means success and one means missing.</summary>
public interface IAvmBus
{
    ushort Read(ushort component, ushort property, out ushort status);
    ushort Write(ushort component, ushort property, ushort value);
    void SystemCall(ushort service, Span<ushort> registers);
}