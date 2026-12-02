namespace ProjectActuate.ActScript;

// Value IDs index the instruction schedule. Block IDs are independent of layout.
// Edge arguments bind a destination merge on arrival, before its first ordinary use.
public sealed record MirEdge(int Target, IReadOnlyList<int> Arguments);
public sealed record MirBasicBlock(int Id, int Start, int End, MirTerminator Terminator,
    IReadOnlyList<MirMerge> Parameters, IReadOnlyList<MirEdge> Successors, IReadOnlyList<int> Predecessors);

public sealed class MirGraph
{
    public IReadOnlyList<MirInstruction> Instructions { get; }
    public IReadOnlyDictionary<int, MirBasicBlock> Blocks { get; }
    private readonly List<int> _order;

    public IReadOnlySet<int> Reachable { get; }
    private MirGraph(IReadOnlyList<MirInstruction> instructions, Dictionary<int, MirBasicBlock> blocks)
    {
        Instructions = instructions;
        Blocks = blocks.AsReadOnly();
        _order = ReversePostorder();
        Reachable = _order.ToHashSet();
    }

    public static MirGraph Create(IReadOnlyList<MirInstruction> instructions) => Create(instructions, false);

    internal static MirGraph Create(IReadOnlyList<MirInstruction> instructions, bool allowDetached)
    {
        var blocks = new Dictionary<int, MirBasicBlock>();
        int id = 0, start = 0;
        void Finish(int end)
        {
            if (start >= end || instructions[end - 1] is not MirTerminator terminator)
                throw Invalid("Missing block terminator.");
            var parameters = new List<MirMerge>();
            for (int i = start; i < end - 1; i++)
            {
                if (instructions[i] is MirTerminator) throw Invalid("Terminator inside a block.");
                if (instructions[i] is MirMerge parameter)
                {
                    if (i != start + parameters.Count || id == 0) throw Invalid("Misplaced block parameter.");
                    parameters.Add(parameter);
                }
            }
            if (id < 0 || !blocks.TryAdd(id, new(id, start, end, terminator, parameters.AsReadOnly(), [], [])))
                throw Invalid("Negative or duplicate block ID.");
        }
        for (int i = 0; i < instructions.Count; i++)
        {
            if (instructions[i] is not MirBlock marker) continue;
            Finish(i);
            id = marker.Block;
            start = i + 1;
        }
        Finish(instructions.Count);
        var predecessors = blocks.Keys.ToDictionary(key => key, _ => new List<int>());
        foreach (var block in blocks.Values.ToArray())
        {
            int[] targets = block.Terminator switch
            {
                MirHalt => [],
                MirTripAdvance trip => [trip.More, trip.Exit],
                MirJump jump => [jump.Target],
                MirTest test => [test.WhenTrue, test.WhenFalse],
                MirBranch branch => [branch.RightBlock, branch.BypassBlock],
                _ => throw Invalid("Unknown terminator.")
            };
            List<MirEdge> edges = [];
            foreach (int target in targets)
            {
                if (!blocks.TryGetValue(target, out var destination) || target == 0)
                    throw Invalid("Unknown target or jump into program entry.");
                predecessors[target].Add(block.Id);
                var arguments = new List<int>();
                foreach (var parameter in destination.Parameters)
                {
                    var argument = parameter.Incoming.FirstOrDefault(input => input.Predecessor == block.Id)
                        ?? throw Invalid("Missing merge argument for predecessor.");
                    arguments.Add(argument.Value);
                }
                edges.Add(new(target, arguments.AsReadOnly()));
            }
            blocks[block.Id] = block with { Successors = edges.AsReadOnly() };
        }
        foreach (var (key, incoming) in predecessors)
        {
            var block = blocks[key];
            foreach (var parameter in block.Parameters)
            {
                var supplied = parameter.Incoming.Select(input => input.Predecessor).ToHashSet();
                if (supplied.Count != parameter.Incoming.Count || !supplied.SetEquals(incoming))
                    throw Invalid("Merge does not cover its actual predecessors.");
            }
            blocks[key] = block with { Predecessors = incoming.AsReadOnly() };
        }
        foreach (var block in blocks.Values)
        {
            if (block.Terminator is not MirBranch logical) continue;
            var join = blocks[logical.BypassBlock];
            if (blocks[logical.RightBlock].Start != block.End + 1 ||
                join.Parameters.Count != 1 || join.Parameters[0].Type != HirType.Bool ||
                join.Parameters[0].Incoming.Count != 2 || join.Parameters[0].BypassPredecessor != block.Id ||
                join.Parameters[0].BypassValue != logical.Condition)
                throw Invalid("Short-circuit branch lacks its RHS or typed bypass value.");
        }
        var graph = new MirGraph(instructions, blocks);
        if (!allowDetached && graph.Reachable.Count != blocks.Count) throw Invalid("Detached executable block.");
        graph.ValidateValues();
        return graph;
    }

    private List<int> ReversePostorder()
    {
        var order = new List<int>();
        var seen = new HashSet<int>();
        var visits = new Stack<(int Id, bool Finish)>();
        visits.Push((0, false));
        while (visits.TryPop(out var visit))
        {
            if (visit.Finish) order.Add(visit.Id);
            else if (seen.Add(visit.Id))
            {
                visits.Push((visit.Id, true));
                foreach (var edge in Blocks[visit.Id].Successors) visits.Push((edge.Target, false));
            }
        }
        order.Reverse();
        // The schedule contains executable MIR only. Dead source remains in HIR.

        return order;
    }

    private void ValidateValues()
    {
        var rank = _order.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        var parent = new Dictionary<int, int> { [0] = 0 };
        int CommonDominator(int a, int b)
        {
            while (a != b)
                if (rank[a] > rank[b]) a = parent[a];
                else b = parent[b];
            return a;
        }
        bool changed;
        do
        {
            changed = false;
            foreach (int id in _order.Skip(1))
            {
                int ancestor = Blocks[id].Predecessors.Where(parent.ContainsKey).Aggregate(CommonDominator);
                if (parent.TryGetValue(id, out int old) && ancestor == old) continue;
                parent[id] = ancestor;
                changed = true;
            }
        } while (changed);
        var owners = new int[Instructions.Count];
        foreach (var block in Blocks.Values) Array.Fill(owners, block.Id, block.Start, block.End - block.Start);
        var countdowns = new Dictionary<int, (MirTripInit Init, int Block)>();
        foreach (var block in Blocks.Values)
            for (int i = block.Start; i < block.End; i++)
            {
                if (Instructions[i] is not MirTripInit init) continue;
                if (!init.Counter.Hidden || init.Counter.IsGlobal || init.Counter.Type is not (HirType.UInt16 or HirType.UInt32 or HirType.UInt64) ||
                    init.Trips < 0 || init.Trips - 1 > init.Counter.Type.Max() ||
                    !countdowns.TryAdd(init.Counter.Id, (init, block.Id)) ||
                    i != block.End - 2 || block.Terminator is not MirJump enter || enter.Target != init.Header ||
                    !Blocks.ContainsKey(init.Header) || !Blocks.ContainsKey(init.Body) || !Blocks.ContainsKey(init.Exit) ||
                    !Blocks.TryGetValue(init.Latch, out var latch) || latch.Terminator is not MirTripAdvance advance ||
                    advance.Counter != init.Counter || advance.Exit != init.Exit)
                    throw Invalid("Invalid private trip initialization, width or latch.");
            }
        foreach (var block in Blocks.Values)
        {
            if (block.Terminator is MirTripAdvance advance &&
                (!countdowns.TryGetValue(advance.Counter.Id, out var info) || info.Init.Latch != block.Id ||
                Blocks[advance.More].Start != block.End + 1 || Reachable.Contains(block.Id) &&
                (!Reachable.Contains(info.Block) || CommonDominator(info.Block, block.Id) != info.Block)))
                throw Invalid("Countdown advance lacks a dominating initializer or fall-through.");
            if (!Reachable.Contains(block.Id)) continue;
            HirType Use(int value, int at)
            {
                if ((uint)value >= Instructions.Count || Instructions[value] is not MirWord definition)
                    throw Invalid("Operand has no value definition.");
                int owner = owners[value];
                if (!Reachable.Contains(owner) || (owner == block.Id ? value >= at : CommonDominator(owner, block.Id) != owner))
                    throw Invalid("Value definition does not dominate use.");
                return definition.Type;
            }
            for (int i = block.Start; i < block.End; i++)
            {
                switch (Instructions[i])
                {
                    case MirStore s when countdowns.ContainsKey(s.Symbol.Id):
                    case MirLoad l when countdowns.ContainsKey(l.Symbol.Id):
                        throw Invalid("Private countdown referenced by ordinary memory operation.");
                    case MirBinary binary:
                        CheckBinary(binary, Use(binary.Left, i), Use(binary.Right, i));
                        break;
                    case MirUnary unary:
                        if (Use(unary.Operand, i) != unary.Type ||
                            !(unary.Type == HirType.Bool ? unary.Operator == "not" : unary.Operator is "+" or "-" or "~"))
                            throw Invalid("Unary operand or result type mismatch.");
                        break;
                    case MirConvert cast when Use(cast.Operand, i) == HirType.Bool || cast.Type == HirType.Bool:
                        throw Invalid("Expected an integer conversion.");
                    case MirConstant literal when !literal.Type.Fits(literal.Value):
                        throw Invalid("Constant does not fit its type.");
                    case MirStore store when Use(store.Value, i) != store.Symbol.Type:
                        throw Invalid("Store type mismatch.");
                    case MirTest test when Use(test.Condition, i) != HirType.Bool:
                    case MirBranch branch when Use(branch.Condition, i) != HirType.Bool:
                        throw Invalid("Branch condition requires bool.");
                }
            }
            foreach (var edge in block.Successors)
                for (int p = 0; p < edge.Arguments.Count; p++)
                    if (Use(edge.Arguments[p], block.End) != Blocks[edge.Target].Parameters[p].Type)
                        throw Invalid("Edge argument type mismatch.");
        }
    }

    // Arithmetic operands have already been promoted by the numeric binder.
    // Validate the representation here without redoing source-level inference.
    private static void CheckBinary(MirBinary op, HirType left, HirType right)
    {
        bool valid = op.Operator switch
        {
            "<<" or ">>" => left != HirType.Bool && right != HirType.Bool && !right.IsSigned() && op.Type == left,
            "==" or "!=" => left == right && op.Type == HirType.Bool,
            "<" or "<=" or ">" or ">=" => left != HirType.Bool && left == right && op.Type == HirType.Bool,
            "xor" => left == HirType.Bool && right == left && op.Type == left,
            "+" or "-" or "*" or "/" or "mod" or "&" or "|" or "^" =>
                left != HirType.Bool && left == right && op.Type == left,
            _ => false
        };
        if (!valid) throw Invalid("Binary operand or result type mismatch.");
    }

    internal void CheckAssignment(IReadOnlyList<HirSymbol> symbols)
    {
        var entry = symbols.Where(s => s.IsGlobal).Select(s => s.Id).ToHashSet();
        // Unvisited predecessors start at top. Facts decrease as more incoming
        // paths become known. Delay read diagnostics until the fixed point.
        var output = new Dictionary<int, HashSet<int>>();
        HashSet<int> Input(MirBasicBlock block)
        {
            if (block.Id == 0) return new(entry);
            using var known = block.Predecessors.Where(output.ContainsKey).GetEnumerator();
            if (!known.MoveNext()) throw Invalid("Reachable block lacks an analyzed predecessor.");
            var facts = new HashSet<int>(output[known.Current]);
            while (known.MoveNext()) facts.IntersectWith(output[known.Current]);
            return facts;
        }
        void Transfer(MirBasicBlock block, HashSet<int> facts, bool checkReads)
        {
            for (int i = block.Start; i < block.End; i++)
                switch (Instructions[i])
                {
                    case MirDeclare declaration: facts.Remove(declaration.Symbol.Id); break;
                    case MirLeaveScope scope: facts.ExceptWith(scope.Locals); break;
                    case MirStore store: facts.Add(store.Symbol.Id); break;
                    case MirLoad load when checkReads && !facts.Contains(load.Symbol.Id):
                        throw Binder.Unassigned(load.Symbol, load.Span);
                }
        }
        var queue = new Queue<int>(_order);
        var queued = _order.ToHashSet();
        while (queue.TryDequeue(out int id))
        {
            queued.Remove(id);
            var facts = Input(Blocks[id]);
            Transfer(Blocks[id], facts, false);
            if (output.TryGetValue(id, out var old) && old.SetEquals(facts)) continue;
            output[id] = facts;
            foreach (var edge in Blocks[id].Successors)
                if (queued.Add(edge.Target)) queue.Enqueue(edge.Target);
        }
        foreach (var block in Blocks.Values.Where(b => Reachable.Contains(b.Id))) Transfer(block, Input(block), true);
    }

    private static InvalidOperationException Invalid(string message) => new("Invalid MIR graph: " + message);
}
