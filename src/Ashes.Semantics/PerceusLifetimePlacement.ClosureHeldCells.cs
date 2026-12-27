namespace Ashes.Semantics;

internal static partial class PerceusLifetimePlacement
{
    private static HashSet<int> BorrowingArenaCells(
        List<IrInst> instructions,
        ArenaCellRetain retain,
        HashSet<int> arenaAdtCells,
        HashSet<int> ownerAliases,
        IReadOnlySet<IrInst>? hints,
        IReadOnlySet<IrInst>? callResultCopies)
        => retain switch
        {
            ArenaCellRetain.Borrow => arenaAdtCells,
            ArenaCellRetain.RetainUnlessClosureHeld => WithClosureHeldCells(instructions, SuccessorCellsCopiedWithoutRelease(instructions, hints), arenaAdtCells, ownerAliases, hints, callResultCopies),
            _ => SuccessorCellsCopiedWithoutRelease(instructions, hints),
        };

    // An arena cell only closures hold (`let r = Hold(t)(..) in let q = Hold(u)(given (j) -> .. r ..) in
    // loop(i - 1)(q)`). The back edge's copy of `q` releases what `q` itself stores; a closure it
    // stores is copied with references of its own to all it captured, `r`'s fields among them. No copy
    // takes over a reference `r` stored, yet the copy of `q` made the store of `t` into `r` retain
    // one. Such a cell borrows the owner: the arena cells of the function no releasing copy and no
    // return reads, in themselves, through a slot, a cell around them or a call that may answer
    // what a closure captured (GRC_NO_CLOSUREHELDCELLBORROWS).
    private static HashSet<int> WithClosureHeldCells(
        List<IrInst> instructions,
        HashSet<int> borrowing,
        HashSet<int> arenaAdtCells,
        HashSet<int> ownerAliases,
        IReadOnlySet<IrInst>? childRetainingCopies,
        IReadOnlySet<IrInst>? callResultCopies)
    {
        if (!RuleSwitches.CLOSUREHELDCELLBORROWS
            || !instructions.Exists(instruction => instruction is IrInst.SetAdtField store && arenaAdtCells.Contains(store.Ptr) && ownerAliases.Contains(store.Source))
            || instructions.Exists(instruction => instruction is IrInst.AwaitTask))
        {
            return borrowing;
        }

        var graph = new ValueSources(instructions, callResultCopies);
        var pending = new Stack<(int Temp, bool Opened)>();
        foreach (IrInst instruction in instructions)
        {
            switch (instruction)
            {
                case IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization } copy
                    when !CopiesBytesOnly(copy) && childRetainingCopies?.Contains(copy) != true && callResultCopies?.Contains(copy) != true:
                    pending.Push((copy.SrcTemp, false));
                    break;
                case IrInst.Return ret:
                    pending.Push((ret.Source, true));
                    break;
                case IrInst.StoreMemOffset store when !graph.IsAllocation(store.BasePtr) && callResultCopies?.Contains(store) != true:
                    pending.Push((store.Source, true));
                    break;
                case IrInst.SetAdtField store when !graph.IsAllocation(store.Ptr):
                    pending.Push((store.Source, true));
                    break;
            }
        }

        var reached = new HashSet<(int Temp, bool Opened)>();
        while (pending.TryPop(out (int Temp, bool Opened) value))
        {
            if (reached.Add(value))
            {
                graph.PushSources(value.Temp, value.Opened, pending);
            }
        }

        HashSet<int> held = [.. arenaAdtCells.Where(cell => !reached.Contains((cell, false)) && !reached.Contains((cell, true)))];
        held.UnionWith(borrowing);
        return held;
    }

    // What each temp of a function may have been made of.
    private sealed class ValueSources
    {
        private readonly Dictionary<int, List<IrInst>> _definitions = [];
        private readonly Dictionary<int, List<int>> _slotStores = [];
        private readonly Dictionary<int, List<int>> _cellStores = [];

        // The reads of a call's result behind its copy: a counted value with references of its own.
        private readonly IReadOnlySet<IrInst>? _ownedResults;

        public ValueSources(List<IrInst> instructions, IReadOnlySet<IrInst>? ownedResults)
        {
            _ownedResults = ownedResults;
            foreach (IrInst instruction in instructions)
            {
                switch (instruction)
                {
                    case IrInst.StoreLocal store:
                        Add(_slotStores, store.Slot, store.Source);
                        break;
                    case IrInst.StoreMemOffset store:
                        Add(_cellStores, store.BasePtr, store.Source);
                        break;
                    case IrInst.SetAdtField store:
                        Add(_cellStores, store.Ptr, store.Source);
                        break;
                }

                foreach (int target in StateMachineTransform.GetDefinedTemps(instruction))
                {
                    Add(_definitions, target, instruction);
                }
            }
        }

        // A cell made here: what is stored into it is found from the cell. A counted copy is given
        // children that are counted, each with a reference of its own.
        public bool IsAllocation(int temp)
            => _definitions.TryGetValue(temp, out List<IrInst>? definitions)
                && definitions.TrueForAll(definition => definition is IrInst.Alloc or IrInst.AllocStack or IrInst.AllocAdt or IrInst.AllocAdtStack or IrInst.AllocReusing or IrInst.AllocAdtToSpace or IrInst.CopyOutArena { RuntimeManaged: true });

        // A closure is opened by a call only: until then what it captured is not a part of the value.
        public void PushSources(int temp, bool opened, Stack<(int Temp, bool Opened)> pending)
        {
            if (_cellStores.TryGetValue(temp, out List<int>? stored))
            {
                stored.ForEach(source => pending.Push((source, opened)));
            }

            if (!_definitions.TryGetValue(temp, out List<IrInst>? definitions))
            {
                return;
            }

            foreach (IrInst definition in definitions)
            {
                switch (definition)
                {
                    case IrInst.LoadLocal when _ownedResults?.Contains(definition) == true:
                        break;
                    case IrInst.LoadLocal load:
                        if (_slotStores.TryGetValue(load.Slot, out List<int>? values))
                        {
                            values.ForEach(source => pending.Push((source, opened)));
                        }

                        break;
                    case IrInst.MakeClosure or IrInst.MakeClosureStack when !opened:
                    case IrInst.ConcatStr or IrInst.ConcatStrN or IrInst.ConcatStrTip:
                    case IrInst.CopyOutArena { RuntimeManaged: true } or IrInst.CopyOutClosure { RuntimeManaged: true }:
                        break;
                    case IrInst.CallClosure or IrInst.CallKnown:
                        PushUsed(definition, true, pending);
                        break;
                    default:
                        PushUsed(definition, opened, pending);
                        break;
                }
            }
        }

        private static void PushUsed(IrInst instruction, bool opened, Stack<(int Temp, bool Opened)> pending)
        {
            foreach (int used in StateMachineTransform.GetUsedTemps(instruction))
            {
                pending.Push((used, opened));
            }
        }

        private static void Add<T>(Dictionary<int, List<T>> lists, int key, T value)
        {
            if (!lists.TryGetValue(key, out List<T>? list))
            {
                list = [];
                lists[key] = list;
            }

            list.Add(value);
        }
    }
}
