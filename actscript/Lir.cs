using System;
using System.Collections.Generic;
using System.Globalization;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScript;

public enum LirOpcode
{
    MOVI, LDWA, STWA, ADD, SUB, HALT, LDBA, STBA, NEG, SBC, AND, SHL, SAR,
    MUL, DIV, SDIV, MOD, SMOD, OR, XOR, SHR, NOT, CMP, TEST,
    JZ, JNZ, JC, JNC, JBE, JA, JL, JLE, JG, JGE, JMP, ADC, MOV, INC, DEC
}

[Flags]
public enum WordRegisters { None = 0, R0 = 1, R1 = 2, R2 = 4, R3 = 8, R4 = 16, R5 = 32 }

public sealed record LirInstruction(LirOpcode Opcode, SourceSpan Span, int Register = 0,
    int OtherRegister = 0, string? Label = null, short Immediate = 0, int ByteOffset = 0,
    MainExit? Exit = null)
{
    public string? FlowRole { get; init; }
    private static WordRegisters Mask(int register) => (WordRegisters)(1 << register);

    public bool IsBranch => Opcode is LirOpcode.JMP or LirOpcode.JZ or LirOpcode.JNZ or LirOpcode.JC or LirOpcode.JNC
        or LirOpcode.JBE or LirOpcode.JA or LirOpcode.JL or LirOpcode.JLE or LirOpcode.JG or LirOpcode.JGE;

    public bool MayFault => Opcode is LirOpcode.DIV or LirOpcode.SDIV or LirOpcode.MOD or LirOpcode.SMOD;

    private bool RegisterPair => Opcode is LirOpcode.ADD or LirOpcode.ADC or LirOpcode.SUB or LirOpcode.SBC or LirOpcode.MUL
        or LirOpcode.DIV or LirOpcode.SDIV or LirOpcode.MOD or LirOpcode.SMOD or LirOpcode.AND or LirOpcode.OR
        or LirOpcode.XOR or LirOpcode.SHL or LirOpcode.SAR or LirOpcode.SHR or LirOpcode.CMP or LirOpcode.TEST;

    public WordRegisters Reads => Opcode switch
    {
        LirOpcode.STWA or LirOpcode.STBA or LirOpcode.NEG or LirOpcode.NOT or LirOpcode.INC or LirOpcode.DEC => Mask(Register),
        LirOpcode.MOV => Mask(OtherRegister),
        _ when RegisterPair => Mask(Register) | Mask(OtherRegister),
        _ => WordRegisters.None,
    };
    public WordRegisters Writes => Opcode switch
    {
        LirOpcode.STWA or LirOpcode.STBA or LirOpcode.HALT or LirOpcode.TEST or LirOpcode.CMP => WordRegisters.None,
        _ when IsBranch => WordRegisters.None,
        _ => Mask(Register),
    };
    public AvmFlags ReadFlags => Opcode switch
    {
        LirOpcode.ADC or LirOpcode.SBC or LirOpcode.JC or LirOpcode.JNC => AvmFlags.Carry,
        LirOpcode.JZ or LirOpcode.JNZ => AvmFlags.Zero,
        LirOpcode.JBE or LirOpcode.JA => AvmFlags.Carry | AvmFlags.Zero,
        LirOpcode.JL or LirOpcode.JGE => AvmFlags.Negative | AvmFlags.Overflow,
        LirOpcode.JLE or LirOpcode.JG => AvmFlags.Negative | AvmFlags.Overflow | AvmFlags.Zero,
        _ => AvmFlags.None,
    };
    // These are flag clobbers. A shift with an effective zero count preserves its inputs.
    public AvmFlags WrittenFlags => RegisterPair || Opcode is LirOpcode.NEG or LirOpcode.NOT or LirOpcode.INC or LirOpcode.DEC
        ? AvmFlags.Zero | AvmFlags.Negative | AvmFlags.Overflow | AvmFlags.Carry : AvmFlags.None;

    // The decoder renders word operands in canonical hexadecimal. Supplying
    // that resolved spelling lets the backend compare complete instructions.
    internal string ToAssembly(string? resolvedWord = null) => Opcode switch
    {
        LirOpcode.MOVI => FormattableString.Invariant($"MOVI R{Register}, {resolvedWord ?? Immediate.ToString(CultureInfo.InvariantCulture)}"),
        LirOpcode.LDWA or LirOpcode.STWA or LirOpcode.LDBA or LirOpcode.STBA
            => FormattableString.Invariant($"{Opcode} R{Register}, {resolvedWord ?? AddressExpression()}"),
        _ when IsBranch => $"{Opcode} {resolvedWord ?? Label}",
        _ when RegisterPair || Opcode == LirOpcode.MOV => FormattableString.Invariant($"{Opcode} R{Register}, R{OtherRegister}"),
        LirOpcode.NEG or LirOpcode.NOT or LirOpcode.INC or LirOpcode.DEC => FormattableString.Invariant($"{Opcode} R{Register}"),
        LirOpcode.HALT => "HALT",
        _ => throw new InvalidOperationException("Unknown LIR opcode."),
    };

    private string? AddressExpression() => ByteOffset == 0 ? Label : FormattableString.Invariant($"{Label} + {ByteOffset}");
}

public sealed record LirLabel(string Name, int InstructionIndex, SourceSpan Span,
    HirType? ResultType = null, int? ResultRegister = null,string? FlowRole=null);

// Instruction indices. [Start, End) covers the inline operator after its
// operands have been materialized. [Header, Latch] is its counted loop.
public sealed record LirKernel(string Operator, HirType Type, SourceSpan Span,
    int Start, int Header, int Latch, int End);

public sealed record LirTrip(MirTripInit Init, int Start, int Initialized, int Latch = -1, int Advanced = -1);
public sealed record LirProgram(IReadOnlyList<LirInstruction> Instructions, int TemporarySlots, int SpillStores)
{
    public IReadOnlyList<LirTrip> Trips { get; init; } = [];
    public IReadOnlyList<LirLabel> Labels { get; init; } = [];
    public IReadOnlyList<LirKernel> Kernels { get; init; } = [];
}

internal sealed partial class LirLowering
{
    private readonly List<LirInstruction> _code = [];
    private readonly List<LirLabel> _labels = [];
    private readonly List<LirKernel> _kernels = [];
    private readonly Stack<OpenBranch> _branches = new();
    private readonly record struct OpenBranch(MirBranch Branch, int Predecessor, int Depth);
    // MIR produces operands left to right. Keep their IDs in evaluation order.
    // A native value at depth d uses register d % 2 or a leased spill word.
    // Wide values reserve word ranges in the same pool.
    private readonly List<int> _values = [];
    private readonly int[] _registerDepth = [-1, -1];
    private readonly Dictionary<int, int> _nativeSpills = [];
    private readonly List<bool> _occupiedWords = [];
    private int _spillStores;

    internal static string SymbolLabel(HirSymbol symbol) => "binding_" + symbol.Id.ToString(CultureInfo.InvariantCulture);
    internal static string TempLabel(int depth) => "temp_" + depth.ToString(CultureInfo.InvariantCulture);

    internal LirProgram Lower(MirGraph graph)
    {
        var block = graph.Instructions;
        var shortJoins = block.OfType<MirBranch>().Select(b => b.BypassBlock).ToHashSet();
        var joins = new Dictionary<int, Limbs>();
        int currentBlock = 0, previousBlock = 0;
        for (int id = 0; id < block.Count; id++)
        {
            if (block[id] is MirBlock marker && !graph.Reachable.Contains(marker.Block))
            {
                id = graph.Blocks[marker.Block].End - 1;
                continue;
            }
            int firstInstruction = _code.Count;
            switch (block[id])
            {
                case MirTripInit init:
                    InitTrip(init);
                    break;
                case MirTripAdvance advance:
                    AdvanceTrip(advance);
                    break;
                case MirDeclare or MirLeaveScope:
                    break;
                case MirJump jump:
                    var parameters = graph.Blocks[jump.Target].Parameters;
                    if (parameters.Count > 0 && !shortJoins.Contains(jump.Target))
                    {
                        var parameter = parameters.Single();
                        var incoming = parameter.Incoming.Single(v => v.Predecessor == currentBlock);
                        if (!joins.TryGetValue(jump.Target, out var slot))
                        {
                            int words = Math.Max(1, parameter.Type.ByteWidth() / 2);
                            slot = new(RentWords(words), words);
                            joins.Add(jump.Target, slot);
                        }
                        int depth = _values.Count - 1;
                        if (parameter.Type.ByteWidth() > 2)
                        {
                            var limbs = TakeWide(depth, incoming.Value);
                            for (int i = 0; i < limbs.Count; i++)
                            {
                                LoadLimb(2, limbs, i, jump.Span);
                                StoreLimb(2, slot, i, jump.Span);
                            }
                            ReleaseWords(limbs.Slot, limbs.Count);
                        }
                        else
                        {
                            int reg = OperandAt(depth, incoming.Value, jump.Span);
                            StoreLimb(reg, slot, 0, jump.Span);
                            _registerDepth[reg] = -1;
                        }
                        _values.RemoveAt(depth);
                    }
                    if (id + 1 >= block.Count || block[id + 1] is not MirBlock destination || destination.Block != jump.Target)
                        _code.Add(new(LirOpcode.JMP, jump.Span, Label: BlockLabel(jump.Target)));
                    break;
                case MirTest test:
                    int depthOfGuard = _values.Count - 1;
                    int guard = OperandAt(depthOfGuard, test.Condition, test.Span);
                    int outer = 1 - guard;
                    if (_registerDepth[outer] >= 0)
                    {
                        Spill(_registerDepth[outer], outer, test.Span);
                        _registerDepth[outer] = -1;
                    }
                    _code.Add(new(LirOpcode.TEST, test.Span, guard, guard));
                    _code.Add(new(LirOpcode.JZ, test.Span, Label: BlockLabel(test.WhenFalse)));
                    if (id + 1 >= block.Count || block[id + 1] is not MirBlock yes || yes.Block != test.WhenTrue)
                        _code.Add(new(LirOpcode.JMP, test.Span, Label: BlockLabel(test.WhenTrue)));
                    _values.RemoveAt(depthOfGuard);
                    _registerDepth[guard] = -1;
                    break;
                case MirConstant constant when constant.Type.ByteWidth() > 2:
                    WideConstant(id, constant);
                    break;
                case MirConstant constant:
                    int immediateRegister = Push(id, constant.Span);
                    _code.Add(new(LirOpcode.MOVI, constant.Span, immediateRegister, Immediate: unchecked((short)constant.Value)));
                    break;
                case MirLoad load when load.Type.ByteWidth() > 2:
                    WideLoad(id, load);
                    break;
                case MirLoad load:
                    int loadRegister = Push(id, load.Span);
                    var loadOpcode = load.Type.ByteWidth() == 1 ? LirOpcode.LDBA : LirOpcode.LDWA;
                    _code.Add(new(loadOpcode, load.Span, loadRegister, Label: SymbolLabel(load.Symbol)));
                    if (load.Type == HirType.Int8)
                        NormalizeByte(HirType.Int8, loadRegister, load.Span);
                    else if (load.Type == HirType.Bool)
                    {
                        // NEG sets carry only for zero. SBC r,r turns a borrow into
                        // FFFF. The final NEG produces a canonical 0 or 1.
                        _code.Add(new(LirOpcode.NEG, load.Span, loadRegister));
                        _code.Add(new(LirOpcode.SBC, load.Span, loadRegister, loadRegister));
                        _code.Add(new(LirOpcode.NEG, load.Span, loadRegister));
                    }
                    break;
                case MirUnary unary when unary.Type.ByteWidth() > 2:
                    WideUnary(id, unary);
                    break;
                case MirUnary unary:
                    LowerUnary(id, unary);
                    break;
                case MirConvert convert when convert.Type.ByteWidth() > 2 || ((MirWord)block[convert.Operand]).Type.ByteWidth() > 2:
                    WideConvert(id, convert, ((MirWord)block[convert.Operand]).Type);
                    break;
                case MirConvert convert:
                    int converted = ReplaceTop(id, convert.Operand, convert.Span);
                    if (((MirWord)block[convert.Operand]).Type != convert.Type)
                        NormalizeByte(convert.Type, converted, convert.Span);
                    break;
                case MirBinary binary when ((MirWord)block[binary.Left]).Type.ByteWidth() > 2 ||
                        ((MirWord)block[binary.Right]).Type.ByteWidth() > 2:
                    WideBinary(id, binary, ((MirWord)block[binary.Left]).Type, ((MirWord)block[binary.Right]).Type);
                    break;
                case MirBinary binary:
                    LowerBinary(id, binary, ((MirWord)block[binary.Left]).Type);
                    break;
                case MirBranch branch:
                    if (block[branch.Condition] is not MirWord { Type: HirType.Bool } ||
                        id + 1 >= block.Count || block[id + 1] is not MirBlock rhs || rhs.Block != branch.RightBlock)
                        throw new InvalidOperationException("Invalid MIR condition or fall-through block.");
                    Branch(branch, currentBlock);
                    break;
                case MirBlock label:
                    previousBlock = currentBlock;
                    currentBlock = label.Block;
                    if (id + 1 >= block.Count || block[id + 1] is not MirMerge)
                        Mark(BlockLabel(label.Block), label.Span,role:label.FlowRole);
                    break;
                case MirMerge merge when joins.Remove(currentBlock, out var slotAtJoin):
                    Mark(BlockLabel(currentBlock), merge.Span, merge.Type);
                    if (merge.Type.ByteWidth() > 2)
                    {
                        _values.Add(id);
                        _wideValues.Add(id, slotAtJoin);
                    }
                    else
                    {
                        LoadLimb(Push(id, merge.Span), slotAtJoin, 0, merge.Span);
                        ReleaseWords(slotAtJoin.Slot, 1);
                    }
                    break;
                case MirMerge merge:
                    Merge(id, merge, previousBlock, currentBlock, block);
                    break;
                case MirStore store when store.Symbol.Type.ByteWidth() > 2:
                    WideStore(store);
                    break;
                case MirStore store:
                    if (!store.Symbol.Hidden && _values.Count != 1)
                        throw new InvalidOperationException("MIR store must consume the complete assignment value.");
                    int register = OperandAt(_values.Count-1, store.Value, store.Span);
                    var storeOpcode = store.Symbol.Type.ByteWidth() == 1 ? LirOpcode.STBA : LirOpcode.STWA;
                    _code.Add(new(storeOpcode, store.Span, register, Label: SymbolLabel(store.Symbol)));
                    _values.RemoveAt(_values.Count-1);
                    _registerDepth[register] = -1;
                    break;
                case MirHalt halt when _values.Count == 0 && _branches.Count == 0:
                    _code.Add(new(LirOpcode.HALT, halt.Span, Exit: halt.Kind));
                    break;
                default:
                    throw new InvalidOperationException("Invalid MIR block or terminator.");
            }
            if (block[id].FlowRole is { } role)
                for (int i=firstInstruction;i<_code.Count;i++) _code[i]=_code[i] with { FlowRole=role };
        }
        if (_nativeSpills.Count != 0 || _wideValues.Count != 0 || _occupiedWords.Contains(true))
            throw new InvalidOperationException("Temporary storage remains live at program exit.");
        return new(_code.AsReadOnly(), _occupiedWords.Count, _spillStores)
        {
            Labels = _labels.AsReadOnly(), Kernels = _kernels.AsReadOnly(), Trips = _trips.Values.ToArray()
        };
    }

    private int ReplaceTop(int id, int operand, SourceSpan span)
    {
        int depth = _values.Count - 1;
        int register = OperandAt(depth, operand, span);
        _values[depth] = id;
        return register;
    }

    // Keep every live register sign- or zero-extended according to its MIR type.
    // Widening a canonical byte therefore needs no additional instruction.
    private void NormalizeByte(HirType type, int register, SourceSpan span)
    {
        const int scratch = 2;
        if (type == HirType.Int8)
        {
            _code.Add(new(LirOpcode.MOVI, span, scratch, Immediate: 8));
            _code.Add(new(LirOpcode.SHL, span, register, scratch));
            _code.Add(new(LirOpcode.SAR, span, register, scratch));
        }
        else if (type == HirType.UInt8)
        {
            _code.Add(new(LirOpcode.MOVI, span, scratch, Immediate: 255));
            _code.Add(new(LirOpcode.AND, span, register, scratch));
        }
    }

    private int Push(int id, SourceSpan span)
    {
        int depth = _values.Count;
        int register = ClaimRegister(depth, span);
        _values.Add(id);
        return register;
    }

    private int ClaimRegister(int depth, SourceSpan span)
    {
        int register = depth % 2;
        int displaced = _registerDepth[register];
        if (displaced >= 0)
        {
            Spill(displaced, register, span);
        }
        _registerDepth[register] = depth;
        return register;
    }

    private int OperandAt(int depth, int expectedId, SourceSpan span)
    {
        if ((uint)depth >= (uint)_values.Count || _values[depth] != expectedId)
            throw new InvalidOperationException("MIR referenced a word outside its live definition.");
        int register = depth % 2;
        if (_registerDepth[register] != depth)
        {
            if (_registerDepth[register] >= 0 || !_nativeSpills.Remove(depth, out int slot))
                throw new InvalidOperationException("Inconsistent spill location for live MIR word.");
            _code.Add(new(LirOpcode.LDWA, span, register, Label: TempLabel(slot)));
            ReleaseWords(slot, 1);
            _registerDepth[register] = depth;
        }
        return register;
    }

    private void Spill(int depth, int register, SourceSpan span)
    {
        // Prefer the historical depth-indexed spill word when it is free.
        // A live multiword value can already own that slot.
        int slot = RentWords(1, depth);
        _nativeSpills.Add(depth, slot);
        _code.Add(new(LirOpcode.STWA, span, register, Label: TempLabel(slot)));
        _spillStores++;
    }

    private static string BlockLabel(int id) => "block_" + id.ToString(CultureInfo.InvariantCulture);
    private void Mark(string name, SourceSpan span, HirType? type = null, int? register = null,string? role=null) =>
        _labels.Add(new(name, _code.Count, span, type, register,role));

    private void Branch(MirBranch branch, int predecessor)
    {
        int depth = _values.Count - 1;
        int register = OperandAt(depth, branch.Condition, branch.Span);
        // The RHS may need both working registers. Park any live outer value
        // before splitting, so its spill slot is valid along both incoming edges.
        int other = 1 - register;
        if (_registerDepth[other] >= 0)
        {
            Spill(_registerDepth[other], other, branch.Span);
            _registerDepth[other] = -1;
        }
        _branches.Push(new(branch, predecessor, depth));
        _code.Add(new(LirOpcode.TEST, branch.Span, register, register));
        var test = branch.BranchOnTrue ? LirOpcode.JNZ : LirOpcode.JZ;
        _code.Add(new(test, branch.Span, Label: BlockLabel(branch.BypassBlock)));
        // On the bypass edge this register already contains the result. The RHS
        // will produce its value at exactly the same evaluation depth/register.
        _values.RemoveAt(depth);
        _registerDepth[register] = -1;
    }

    private void Merge(int id, MirMerge merge, int rightBlock, int joinBlock, IReadOnlyList<MirInstruction> block)
    {
        var incoming = _branches.Pop();
        if (merge.RightPredecessor != rightBlock || incoming.Branch.BypassBlock != joinBlock ||
            merge.BypassPredecessor != incoming.Predecessor || merge.BypassValue != incoming.Branch.Condition ||
            block[merge.RightValue] is not MirWord right || right.Type != merge.Type ||
            block[merge.BypassValue] is not MirWord bypass || bypass.Type != merge.Type ||
            _values.Count != incoming.Depth + 1)
            throw new InvalidOperationException("Incompatible predecessor, type or stack depth at MIR merge.");
        int register = ReplaceTop(id, merge.RightValue, merge.Span);
        Mark(BlockLabel(joinBlock), merge.Span, merge.Type, register);
    }
}
