using System;

namespace ProjectActuate.Avm;

/// <summary>A bounded, instruction-level AVM-16 processor.</summary>
public sealed class AvmCpu
{
    public const int AddressSpaceSize = 65536;
    public const int MinimumMemorySize = 256;
    public const int RegisterCount = 8;
    private const int StatusRegister = 7;

    private readonly byte[] _memory;
    private readonly ushort[] _registers = new ushort[RegisterCount];
    private readonly IAvmBus? _bus;
    private readonly ushort _stackTop;
    private ushort _entry;

    public AvmCpu(int memorySize = AddressSpaceSize, IAvmBus? bus = null)
    {
        if (memorySize < MinimumMemorySize || memorySize > AddressSpaceSize || (memorySize & 1) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(memorySize), "Installed memory must be even and between 256 and 65,536 bytes.");
        }

        _memory = new byte[memorySize];
        _bus = bus;
        _stackTop = (ushort)(memorySize - 2);
        Reset();
    }

    public int MemorySize => _memory.Length;
    public ushort PC { get; private set; }
    public ushort SP { get; private set; }
    public AvmFlags Flags { get; private set; }
    public AvmStatus Status { get; private set; }
    public AvmFault? Fault { get; private set; }
    public ulong Instructions { get; private set; }
    public ulong Cycles { get; private set; }

    public ushort GetRegister(int index) => _registers[index];
    public byte ReadMemory(int address) => _memory[address];

    /// <summary>Replace RAM with the supplied bytes at the selected entry address and restart paused.</summary>
    public bool LoadProgram(ReadOnlySpan<byte> bytes, ushort address = 0)
    {
        if (bytes.IsEmpty || !HasMemory(address, bytes.Length))
        {
            return false;
        }

        Array.Clear(_memory);
        bytes.CopyTo(_memory.AsSpan(address));
        _entry = address;
        Reset();
        return true;
    }

    /// <summary>Restart at the last entry with a fresh CPU state and the current RAM contents.</summary>
    public void Reset()
    {
        Array.Clear(_registers);
        PC = _entry;
        SP = _stackTop;
        Flags = AvmFlags.None;
        Status = AvmStatus.Paused;
        Fault = null;
        Instructions = 0;
        Cycles = 0;
    }

    public bool Run()
    {
        if (Status != AvmStatus.Paused)
        {
            return false;
        }

        Status = AvmStatus.Running;
        return true;
    }

    public void Pause()
    {
        if (Status == AvmStatus.Running)
        {
            Status = AvmStatus.Paused;
        }
    }

    /// <summary>Retire one paused instruction. Returns false if the CPU is ineligible or traps.</summary>
    public bool Step()
    {
        return Status == AvmStatus.Paused && DecodeForExecution(out Operands operands) && Retire(operands);
    }

    /// <summary>Retire a bounded number of instructions without overdrawing the cycle budget.</summary>
    public int Execute(int cycleBudget, int instructionLimit = 4096)
    {
        int count = 0;
        while (Status == AvmStatus.Running && cycleBudget > 0 && count < instructionLimit)
        {
            if (!DecodeForExecution(out Operands operands) || operands.Definition.Cycles > cycleBudget || !Retire(operands))
            {
                break;
            }

            cycleBudget -= operands.Definition.Cycles;
            count++;
        }
        return count;
    }

    public bool TrySetRegister(int index, ushort value)
    {
        if (Status != AvmStatus.Paused || (uint)index >= RegisterCount)
        {
            return false;
        }

        _registers[index] = value;
        return true;
    }

    public bool TrySetPC(ushort value)
    {
        if (Status != AvmStatus.Paused || value >= MemorySize)
        {
            return false;
        }

        PC = value;
        return true;
    }

    public bool TrySetSP(ushort value)
    {
        if (Status != AvmStatus.Paused || !IsStackPointer(value))
        {
            return false;
        }

        SP = value;
        return true;
    }

    public bool TryWriteMemory(int address, byte value)
    {
        if (Status != AvmStatus.Paused || !HasMemory(address, 1))
        {
            return false;
        }

        _memory[address] = value;
        return true;
    }

    /// <summary>Inspect the instruction currently in RAM at the given address without changing state.</summary>
    public AvmDecodedInstruction Decode(ushort address)
    {
        if (!TryDecode(address, out Operands operands, out AvmFault? fault))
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

    private readonly record struct Operands(
        AvmInstructionDefinition Definition, int First, int Second, int Third, ushort Word);

    private bool DecodeForExecution(out Operands operands)
    {
        if (TryDecode(PC, out operands, out AvmFault? fault))
        {
            return true;
        }

        Fault = fault;
        Status = AvmStatus.Faulted;
        return false;
    }

    private bool TryDecode(ushort address, out Operands operands, out AvmFault? fault)
    {
        operands = default;
        if (!HasMemory(address, 1))
        {
            fault = new(AvmFaultCode.InstructionOutOfRange, address, "The program counter is outside installed memory.");
            return false;
        }

        byte opcode = _memory[address];
        var definition = AvmInstructionSet.Find(opcode);
        if (definition is null)
        {
            fault = new(AvmFaultCode.InvalidOpcode, address, $"Invalid opcode 0x{opcode:X2}.");
            return false;
        }

        if (!HasMemory(address, definition.Length))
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
        int first = registerCount >= 1 ? _memory[address + 1] : 0;
        int second = registerCount >= 2 ? _memory[address + 2] : 0;
        int third = registerCount == 3 ? _memory[address + 3] : 0;
        if (first >= RegisterCount || second >= RegisterCount || third >= RegisterCount ||
            (opcode == (byte)AvmOpcode.In && first == StatusRegister))
        {
            string message = opcode == (byte)AvmOpcode.In && first == StatusRegister
                ? "IN must use R0 through R6 as its destination. R7 receives the status."
                : $"{definition.Name} contains an invalid register operand.";
            fault = new(AvmFaultCode.InvalidRegister, address, message);
            return false;
        }

        ushort word = format switch
        {
            AvmOperandFormat.Word => ReadWord(address + 1),
            AvmOperandFormat.RegisterWord => ReadWord(address + 2),
            _ => 0,
        };
        operands = new(definition, first, second, third, word);
        fault = null;
        return true;
    }

    private bool Retire(Operands operands)
    {
        var opcode = (AvmOpcode)operands.Definition.Opcode;
        int first = operands.First;
        ushort left = _registers[first];
        ushort right = _registers[operands.Second];
        ushort word = operands.Word;
        ushort next = unchecked((ushort)(PC + operands.Definition.Length));

        switch (opcode)
        {
            case AvmOpcode.Nop:
                break;
            case AvmOpcode.Halt:
                Status = AvmStatus.Halted;
                break;
            case AvmOpcode.Mov:
                _registers[first] = right;
                break;
            case AvmOpcode.Movi:
                _registers[first] = word;
                break;
            case AvmOpcode.Ldb:
            case AvmOpcode.Ldw:
            case AvmOpcode.Ldba:
            case AvmOpcode.Ldwa:
                if (!Load(first, opcode is AvmOpcode.Ldb or AvmOpcode.Ldw ? right : word,
                          opcode is AvmOpcode.Ldw or AvmOpcode.Ldwa))
                {
                    return false;
                }
                break;
            case AvmOpcode.Stb:
            case AvmOpcode.Stw:
                if (!Store(left, right, opcode == AvmOpcode.Stw))
                {
                    return false;
                }
                break;
            case AvmOpcode.Stba:
            case AvmOpcode.Stwa:
                if (!Store(word, left, opcode == AvmOpcode.Stwa))
                {
                    return false;
                }
                break;

            case AvmOpcode.Getsp:
                _registers[first] = SP;
                break;
            case AvmOpcode.Setsp:
                if (!IsStackPointer(left))
                {
                    return Fail(AvmFaultCode.InvalidStackPointer,
                        $"Stack pointer 0x{left:X4} must be even and at most 0x{_stackTop:X4}.");
                }
                SP = left;
                break;

            case AvmOpcode.Add:
                _registers[first] = Add(left, right, 0);
                break;
            case AvmOpcode.Adc:
                _registers[first] = Add(left, right, HasFlag(AvmFlags.Carry) ? 1 : 0);
                break;
            case AvmOpcode.Sub:
                _registers[first] = Subtract(left, right, 0);
                break;
            case AvmOpcode.Sbc:
                _registers[first] = Subtract(left, right, HasFlag(AvmFlags.Carry) ? 0 : 1);
                break;
            case AvmOpcode.Mul:
                uint product = (uint)left * right;
                _registers[first] = SetFlags(unchecked((ushort)product), product > ushort.MaxValue,
                    OutOfSignedRange(Signed(left) * Signed(right)));
                break;
            case AvmOpcode.Div:
            case AvmOpcode.Mod:
            case AvmOpcode.Sdiv:
            case AvmOpcode.Smod:
                if (!Divide(opcode, first, left, right))
                {
                    return false;
                }
                break;
            case AvmOpcode.Inc:
                _registers[first] = Add(left, 1, 0);
                break;
            case AvmOpcode.Dec:
                _registers[first] = Subtract(left, 1, 0);
                break;
            case AvmOpcode.Neg:
                _registers[first] = Subtract(0, left, 0);
                break;
            case AvmOpcode.And:
                _registers[first] = SetFlags((ushort)(left & right));
                break;
            case AvmOpcode.Or:
                _registers[first] = SetFlags((ushort)(left | right));
                break;
            case AvmOpcode.Xor:
                _registers[first] = SetFlags((ushort)(left ^ right));
                break;
            case AvmOpcode.Not:
                _registers[first] = SetFlags(unchecked((ushort)~left));
                break;
            case AvmOpcode.Shl:
            case AvmOpcode.Shr:
            case AvmOpcode.Sar:
                Shift(opcode, first, left, right);
                break;
            case AvmOpcode.Cmp:
                Subtract(left, right, 0);
                break;
            case AvmOpcode.Test:
                SetFlags((ushort)(left & right));
                break;

            case >= AvmOpcode.Jmp and <= AvmOpcode.Jge:
                if (BranchTaken(opcode) && !Jump(word, ref next))
                {
                    return false;
                }
                break;
            case AvmOpcode.Jmpr:
                if (!Jump(left, ref next))
                {
                    return false;
                }
                break;
            case AvmOpcode.Push:
                if (!Push(left))
                {
                    return false;
                }
                break;
            case AvmOpcode.Pop:
                if (!PeekStack(out ushort popped))
                {
                    return false;
                }
                _registers[first] = popped;
                SP += 2;
                break;
            case AvmOpcode.Call:
            case AvmOpcode.Callr:
                ushort returnAddress = next;
                if (!Jump(opcode == AvmOpcode.Callr ? left : word, ref next) || !Push(returnAddress))
                {
                    return false;
                }
                break;
            case AvmOpcode.Ret:
                if (!PeekStack(out ushort target) || !Jump(target, ref next))
                {
                    return false;
                }
                SP += 2;
                break;

            case AvmOpcode.In:
            case AvmOpcode.Out:
            case AvmOpcode.Sys:
                if (!AccessBus(opcode, operands, left, right))
                {
                    return false;
                }
                break;
            default:
                return Fail(AvmFaultCode.InvalidOpcode, $"Unimplemented opcode 0x{(byte)opcode:X2}.");
        }

        PC = next;
        Instructions++;
        Cycles += (ulong)operands.Definition.Cycles;
        return true;
    }

    private bool Fail(AvmFaultCode code, string message)
    {
        Fault = new(code, PC, message);
        Status = AvmStatus.Faulted;
        return false;
    }

    private bool HasMemory(int address, int width) => address >= 0 && address <= MemorySize - width;

    private bool Load(int register, ushort address, bool word)
    {
        if (!HasMemory(address, word ? 2 : 1))
        {
            return Fail(AvmFaultCode.MemoryOutOfRange, $"Read at 0x{address:X4} extends past installed memory.");
        }

        _registers[register] = word ? ReadWord(address) : _memory[address];
        return true;
    }

    private bool Store(ushort address, ushort value, bool word)
    {
        if (!HasMemory(address, word ? 2 : 1))
        {
            return Fail(AvmFaultCode.MemoryOutOfRange, $"Write at 0x{address:X4} extends past installed memory.");
        }

        if (word)
        {
            WriteWord(address, value);
        }
        else
        {
            _memory[address] = unchecked((byte)value);
        }
        return true;
    }

    private ushort ReadWord(int address) => (ushort)(_memory[address] | (_memory[address + 1] << 8));

    private void WriteWord(int address, ushort value)
    {
        _memory[address] = unchecked((byte)value);
        _memory[address + 1] = (byte)(value >> 8);
    }

    private bool Jump(ushort target, ref ushort next)
    {
        if (!HasMemory(target, 1))
        {
            return Fail(AvmFaultCode.JumpOutOfRange, $"Target 0x{target:X4} is outside installed memory.");
        }

        next = target;
        return true;
    }

    private bool IsStackPointer(ushort value) => value <= _stackTop && (value & 1) == 0;

    private bool Push(ushort value)
    {
        if (SP < 2)
        {
            return Fail(AvmFaultCode.StackOverflow, "The stack has no room for another word.");
        }

        SP -= 2;
        WriteWord(SP, value);
        return true;
    }

    private bool PeekStack(out ushort value)
    {
        if (SP == _stackTop)
        {
            value = 0;
            return Fail(AvmFaultCode.StackUnderflow, "The stack is empty.");
        }

        value = ReadWord(SP);
        return true;
    }

    private ushort SetFlags(ushort result, bool carry = false, bool overflow = false)
    {
        Flags = (result == 0 ? AvmFlags.Zero : AvmFlags.None) |
                ((result & 0x8000) != 0 ? AvmFlags.Negative : AvmFlags.None) |
                (carry ? AvmFlags.Carry : AvmFlags.None) |
                (overflow ? AvmFlags.Overflow : AvmFlags.None);
        return result;
    }

    private bool HasFlag(AvmFlags flag) => (Flags & flag) != 0;
    private static int Signed(ushort value) => unchecked((short)value);
    private static bool OutOfSignedRange(int value) => value < short.MinValue || value > short.MaxValue;

    private ushort Add(ushort left, ushort right, int carry)
    {
        int sum = left + right + carry;
        return SetFlags(unchecked((ushort)sum), sum > ushort.MaxValue,
            OutOfSignedRange(Signed(left) + Signed(right) + carry));
    }

    private ushort Subtract(ushort left, ushort right, int borrow)
    {
        int difference = left - right - borrow;
        return SetFlags(unchecked((ushort)difference), difference >= 0,
            OutOfSignedRange(Signed(left) - Signed(right) - borrow));
    }

    private bool Divide(AvmOpcode opcode, int register, ushort left, ushort right)
    {
        if (right == 0)
        {
            return Fail(AvmFaultCode.DivisionByZero, "The divisor is zero.");
        }

        int result = opcode switch
        {
            AvmOpcode.Div => left / right,
            AvmOpcode.Mod => left % right,
            AvmOpcode.Sdiv => Signed(left) / Signed(right),
            _ => Signed(left) % Signed(right),
        };
        _registers[register] = SetFlags(unchecked((ushort)result),
            overflow: opcode == AvmOpcode.Sdiv && OutOfSignedRange(result));
        return true;
    }

    private void Shift(AvmOpcode opcode, int register, ushort value, ushort countOperand)
    {
        int count = countOperand & 0xf;
        if (count == 0)
        {
            return;
        }

        int result = opcode switch
        {
            AvmOpcode.Shl => value << count,
            AvmOpcode.Shr => value >> count,
            _ => Signed(value) >> count,
        };
        int lastBit = opcode == AvmOpcode.Shl ? 16 - count : count - 1;
        _registers[register] = SetFlags(unchecked((ushort)result), ((value >> lastBit) & 1) != 0);
    }

    private bool BranchTaken(AvmOpcode opcode)
    {
        bool zero = HasFlag(AvmFlags.Zero);
        bool carry = HasFlag(AvmFlags.Carry);
        bool negative = HasFlag(AvmFlags.Negative);
        bool overflow = HasFlag(AvmFlags.Overflow);
        bool signedLess = negative != overflow;
        return opcode switch
        {
            AvmOpcode.Jmp => true,
            AvmOpcode.Jz => zero,
            AvmOpcode.Jnz => !zero,
            AvmOpcode.Jc => carry,
            AvmOpcode.Jnc => !carry,
            AvmOpcode.Jn => negative,
            AvmOpcode.Jnn => !negative,
            AvmOpcode.Jv => overflow,
            AvmOpcode.Jnv => !overflow,
            AvmOpcode.Jbe => !carry || zero,
            AvmOpcode.Ja => carry && !zero,
            AvmOpcode.Jl => signedLess,
            AvmOpcode.Jle => signedLess || zero,
            AvmOpcode.Jg => !signedLess && !zero,
            AvmOpcode.Jge => !signedLess,
            _ => false,
        };
    }

    private bool AccessBus(AvmOpcode opcode, Operands operands, ushort left, ushort right)
    {
        try
        {
            switch (opcode)
            {
                case AvmOpcode.In:
                    ushort status = 1;
                    ushort result = _bus is null
                        ? (ushort)0
                        : _bus.Read(right, _registers[operands.Third], out status);
                    _registers[operands.First] = result;
                    _registers[StatusRegister] = status;
                    break;
                case AvmOpcode.Out:
                    ushort written = _bus?.Write(left, right, _registers[operands.Third]) ?? 1;
                    _registers[StatusRegister] = written;
                    break;
                case AvmOpcode.Sys:
                    if (_bus is null)
                    {
                        _registers[StatusRegister] = 1;
                    }
                    else
                    {
                        Span<ushort> scratch = stackalloc ushort[RegisterCount];
                        _registers.AsSpan().CopyTo(scratch);
                        _bus.SystemCall(operands.Word, scratch);
                        scratch.CopyTo(_registers);
                    }
                    break;
            }
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return Fail(AvmFaultCode.HostError, $"{operands.Definition.Name} callback failed. {exception.Message}");
        }

        return true;
    }
}