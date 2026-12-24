namespace Ashes.Semantics;

// `loop(i + 1)(n)(match x with | Name(s) -> Jobs([s]) | o -> o)`: the arm's constructor lies in the
// arena with the list it holds, and the list's cell took a reference to `s`. The join copies the
// constructor onto the reference-counted heap with the list, the copy taking a reference of its own,
// and only the references of the constructor's own fields were released behind it
// (Lowering.CopiedArenaCellRetains.cs): the one the inner cell took was left to nobody. The cells of
// a list only the constructor holds give theirs up as well (GRC_NO_COPIEDARENALISTINCELL).
public sealed partial class Lowering
{
    // The references heads of arena list literals took and nobody was found to release yet, by the
    // function's instructions and the temp.
    private readonly Dictionary<List<IrInst>, Dictionary<int, TypeRef>> _arenaListHeadRetains = new(ReferenceEqualityComparer.Instance);

    private void NoteArenaListHeadRetain(int borrowedTemp, int retainedTemp, TypeRef type)
    {
        if (retainedTemp == borrowedTemp || DefinitionOf(retainedTemp) is not IrInst.RcDup { RuntimeManaged: true })
        {
            return;
        }

        if (!_arenaListHeadRetains.TryGetValue(_inst, out Dictionary<int, TypeRef>? retains))
        {
            retains = [];
            _arenaListHeadRetains[_inst] = retains;
        }

        retains[retainedTemp] = Prune(type);
    }

    // With builtOnTheArm the cell is the value the arm itself hands to the join: every reference is
    // there when the copy is made, and needs neither a slot nor a test.
    private void KeepRetainsOfListsInArenaCell(int cell, bool builtOnTheArm, HashSet<int> parameterSlots, List<CopiedCellRetain> kept)
    {
        if (!_arenaListHeadRetains.TryGetValue(_inst, out Dictionary<int, TypeRef>? noted)
            || noted.Count == 0
            || Environment.GetEnvironmentVariable("GRC_NO_COPIEDARENALISTINCELL") is not null)
        {
            return;
        }

        List<int> lists = [.. _inst.OfType<IrInst.SetAdtField>().Where(field => field.Ptr == cell).Select(field => field.Source)];
        ArenaListIndex index = new(_inst);
        List<(int Temp, TypeRef Type)> retains = [];
        foreach (int list in lists)
        {
            int before = retains.Count;
            bool everyHead = CollectRetainsOfArenaListCells(list, index, noted, parameterSlots, retains);
            if (builtOnTheArm && everyHead && retains.Count - before > LongestReleasedHeadByHead)
            {
                foreach ((int retained, TypeRef _) in retains.Skip(before))
                {
                    _ = noted.Remove(retained);
                }

                kept.Add(new CopiedCellRetain(-1, retains[before].Type, list, WalksList: true));
                retains.RemoveRange(before, retains.Count - before);
            }
        }

        // From the last one back, so that a store put behind a retain moves none still to be placed.
        foreach ((int retained, TypeRef type) in retains.OrderByDescending(retain => index.PositionOf(retain.Temp)))
        {
            _ = noted.Remove(retained);
            if (builtOnTheArm)
            {
                kept.Add(new CopiedCellRetain(-1, type, retained));
                continue;
            }

            int position = index.PositionOf(retained);
            int retainSlot = NewLocal();
            _inst.Insert(position + 1, new IrInst.StoreLocal(retainSlot, retained) { Location = _inst[position].Location });
            ShiftRecordedInstructionIndices(position, 1);
            kept.Add(new CopiedCellRetain(retainSlot, type));
        }
    }

    // A longer literal whose every head took a reference is walked once more when the program runs,
    // behind the copy that has just read it: a release written out for each head of a literal of
    // thousands costs the code generator far more than the literal itself.
    private const int LongestReleasedHeadByHead = 4;

    private void EmitReleaseOfArenaListHeads(int listTemp, TypeRef headType)
    {
        int linkSlot = NewLocal();
        Emit(new IrInst.StoreLocal(linkSlot, listTemp));
        string nextLabel = NewLabel("copied_list_heads_next");
        string endLabel = NewLabel("copied_list_heads_end");
        Emit(new IrInst.Label(nextLabel));
        int linkTemp = NewTemp();
        Emit(new IrInst.LoadLocal(linkTemp, linkSlot));
        EmitSkipUnlessPresent(linkTemp, endLabel);
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, linkTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        EmitRuntimeManagedChildDrop(headTemp, headType);
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, linkTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.StoreLocal(linkSlot, tailTemp));
        Emit(new IrInst.Jump(nextLabel));
        Emit(new IrInst.Label(endLabel));
    }

    // Answers whether each cell of the list, down to its empty end, gave one.
    private bool CollectRetainsOfArenaListCells(
        int listTemp,
        ArenaListIndex index,
        Dictionary<int, TypeRef> noted,
        HashSet<int> parameterSlots,
        List<(int Temp, TypeRef Type)> retains)
    {
        int link = listTemp;
        int before = retains.Count;
        int cells = 0;
        while (index.IsArenaListCellHeldOnce(link))
        {
            cells++;
            int tail = -1;
            foreach (IrInst.StoreMemOffset store in index.StoresInto(link))
            {
                if (store.OffsetBytes == HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex))
                {
                    tail = store.Source;
                }
                else if (noted.TryGetValue(store.Source, out TypeRef? type)
                    && index.DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true } retain
                    && !ReadsLoopParameter(retain.SourceTemp, parameterSlots, index.DefinitionOf)
                    && !CollectsCallArgumentRetain(store.Source)
                    && !index.LocalsHolding(store.Source).Any(slot => _generalRcOwnedSlots.Any(owned => owned.Slot == slot)))
                {
                    retains.Add((store.Source, type));
                }
            }

            link = tail;
        }

        return index.DefinitionOf(link) is IrInst.LoadConstInt { Value: 0 } && retains.Count - before == cells;
    }

    // What the walk along a list asks of the function's instructions, read in one pass: a literal has
    // as many cells as elements.
    private sealed class ArenaListIndex
    {
        private readonly Dictionary<int, int> _positions = [];
        private readonly Dictionary<int, int> _uses = [];
        private readonly Dictionary<int, List<IrInst.StoreMemOffset>> _stores = [];
        private readonly Dictionary<int, List<int>> _locals = [];
        private readonly Dictionary<int, IrInst> _definitions = [];

        public ArenaListIndex(List<IrInst> instructions)
        {
            for (int position = 0; position < instructions.Count; position++)
            {
                IrInst instruction = instructions[position];
                foreach (int defined in StateMachineTransform.GetDefinedTemps(instruction))
                {
                    _positions[defined] = position;
                    _definitions[defined] = instruction;
                }

                NoteUses(instruction);
            }
        }

        public int PositionOf(int temp) => _positions[temp];

        public IrInst? DefinitionOf(int temp) => _definitions.GetValueOrDefault(temp);

        public IReadOnlyList<IrInst.StoreMemOffset> StoresInto(int cell) => _stores.TryGetValue(cell, out List<IrInst.StoreMemOffset>? stores) ? stores : [];

        public IReadOnlyList<int> LocalsHolding(int temp) => _locals.TryGetValue(temp, out List<int>? locals) ? locals : [];

        // An arena list cell whose only use, beside the stores filling it, is the store into its holder.
        public bool IsArenaListCellHeldOnce(int temp)
            => DefinitionOf(temp) is IrInst.Alloc { RuntimeManaged: false } cell
                && cell.SizeBytes == HeapLayouts.List.FixedAllocationSizeBytes
                && _uses.GetValueOrDefault(temp) == 1;

        private void NoteUses(IrInst instruction)
        {
            int filled = -1;
            if (instruction is IrInst.StoreMemOffset fill && fill.Source != fill.BasePtr)
            {
                filled = fill.BasePtr;
                Add(_stores, filled, fill);
            }
            else if (instruction is IrInst.StoreLocal store)
            {
                Add(_locals, store.Source, store.Slot);
            }

            foreach (int used in StateMachineTransform.GetUsedTemps(instruction).Distinct())
            {
                if (used != filled)
                {
                    _uses[used] = _uses.GetValueOrDefault(used) + 1;
                }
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
