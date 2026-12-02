using System;
using System.Collections.Generic;
using System.Globalization;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScript;

public enum LirOpcode { MOVI, LDWA, STWA, ADD, SUB, HALT }

[Flags]
public enum WordRegisters { None = 0, R0 = 1, R1 = 2 }

public sealed record LirInstruction(LirOpcode Opcode, SourceSpan Span, int Register = 0,
    int OtherRegister = 0, string? Label = null, short Immediate = 0)
{
    private static WordRegisters Mask(int register) => (WordRegisters)(1 << register);

    public WordRegisters Reads => Opcode switch
    {
        LirOpcode.STWA => Mask(Register),
        LirOpcode.ADD or LirOpcode.SUB => Mask(Register) | Mask(OtherRegister),
        _ => WordRegisters.None,
    };
    public WordRegisters Writes => Opcode switch
    {
        LirOpcode.STWA or LirOpcode.HALT => WordRegisters.None,
        _ => Mask(Register),
    };
    public AvmFlags WrittenFlags => Opcode is LirOpcode.ADD or LirOpcode.SUB
        ? AvmFlags.Zero | AvmFlags.Negative | AvmFlags.Overflow | AvmFlags.Carry : AvmFlags.None;

    // The decoder renders word operands in canonical hexadecimal. Supplying
    // that resolved spelling lets the backend compare complete instructions.
    internal string ToAssembly(string? resolvedWord = null) => Opcode switch
    {
        LirOpcode.MOVI => FormattableString.Invariant($"MOVI R{Register}, {resolvedWord ?? Immediate.ToString(CultureInfo.InvariantCulture)}"),
        LirOpcode.LDWA or LirOpcode.STWA => FormattableString.Invariant($"{Opcode} R{Register}, {resolvedWord ?? Label}"),
        LirOpcode.ADD or LirOpcode.SUB => FormattableString.Invariant($"{Opcode} R{Register}, R{OtherRegister}"),
        LirOpcode.HALT => "HALT",
        _ => throw new InvalidOperationException("Unknown LIR opcode."),
    };
}

public sealed record LirProgram(IReadOnlyList<LirInstruction> Instructions, int TemporarySlots, int SpillStores);

internal sealed class LirLowering
{
    private readonly List<LirInstruction> _code = [];
    // MIR produces operands left to right. Keep their IDs in evaluation order.
    // Position d uses register d % 2, or temporary word d while that register
    // holds a deeper operand. Slots become reusable as soon as a value is consumed.
    private readonly List<int> _values = [];
    private readonly int[] _registerDepth = [-1, -1];
    private int _temporarySlots;
    private int _spillStores;

    internal static string SymbolLabel(HirSymbol symbol) => "binding_" + symbol.Id.ToString(CultureInfo.InvariantCulture);
    internal static string TempLabel(int depth) => "temp_" + depth.ToString(CultureInfo.InvariantCulture);

    internal LirProgram Lower(IReadOnlyList<MirInstruction> block)
    {
        for (int id = 0; id < block.Count; id++)
        {
            switch (block[id])
            {
                case MirConstant constant:
                    int immediateRegister = Push(id, constant.Span);
                    _code.Add(new(LirOpcode.MOVI, constant.Span, immediateRegister, Immediate: constant.Value));
                    break;
                case MirLoad load:
                    int loadRegister = Push(id, load.Span);
                    _code.Add(new(LirOpcode.LDWA, load.Span, loadRegister, Label: SymbolLabel(load.Symbol)));
                    break;
                case MirBinary binary:
                    LowerBinary(id, binary);
                    break;
                case MirStore store:
                    if (_values.Count != 1)
                        throw new InvalidOperationException("MIR store must consume the complete assignment value.");
                    int register = OperandAt(0, store.Value, store.Span);
                    _code.Add(new(LirOpcode.STWA, store.Span, register, Label: SymbolLabel(store.Symbol)));
                    _values.RemoveAt(0);
                    _registerDepth[register] = -1;
                    break;
                case MirHalt halt when id == block.Count - 1 && _values.Count == 0:
                    _code.Add(new(LirOpcode.HALT, halt.Span));
                    break;
                default:
                    throw new InvalidOperationException("Invalid MIR block or terminator.");
            }
        }
        return new(_code.AsReadOnly(), _temporarySlots, _spillStores);
    }

    private int Push(int id, SourceSpan span)
    {
        int depth = _values.Count;
        int register = depth % 2;
        int displaced = _registerDepth[register];
        if (displaced >= 0)
        {
            _code.Add(new(LirOpcode.STWA, span, register, Label: TempLabel(displaced)));
            _temporarySlots = Math.Max(_temporarySlots, displaced + 1);
            _spillStores++;
        }
        _registerDepth[register] = depth;
        _values.Add(id);
        return register;
    }

    private int OperandAt(int depth, int expectedId, SourceSpan span)
    {
        if ((uint)depth >= (uint)_values.Count || _values[depth] != expectedId)
            throw new InvalidOperationException("MIR referenced a word outside its live definition.");
        int register = depth % 2;
        if (_registerDepth[register] != depth)
        {
            if (_registerDepth[register] >= 0 || depth >= _temporarySlots)
                throw new InvalidOperationException("Inconsistent spill location for live MIR word.");
            _code.Add(new(LirOpcode.LDWA, span, register, Label: TempLabel(depth)));
            _registerDepth[register] = depth;
        }
        return register;
    }

    private void LowerBinary(int id, MirBinary binary)
    {
        int leftDepth = _values.Count - 2;
        int left = OperandAt(leftDepth, binary.Left, binary.Span);
        int right = OperandAt(leftDepth + 1, binary.Right, binary.Span);
        var opcode = binary.Operator switch
        {
            '+' => LirOpcode.ADD,
            '-' => LirOpcode.SUB,
            _ => throw new InvalidOperationException("Unknown int16 binary operator in MIR."),
        };
        _code.Add(new(opcode, binary.Span, left, right));
        _values.RemoveAt(leftDepth + 1);
        _values[leftDepth] = id;
        _registerDepth[right] = -1;
    }
}
