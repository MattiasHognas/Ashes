namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The words already given a reference of their own, per function body.
    private readonly HashSet<(List<IrInst> Body, int Temp)> _keptMatchedPartsOfArenaLetCells = [];

    // A let-bound arena cell a tail self call hands to a parameter the back edge leaves in the arena
    // (`match mks(i) with | x :: _ -> let a = match x with | Name(s) -> Jobs([s]) | Jobs(js) -> Two("j", js) ..
    // in pong(i + 1)(n)(a)(st :: acc)` in a group whose state is consed onto an accumulator): the cell
    // borrows the part matched out of a counted value of this round, or holds it by a reference an
    // owned slot gives back at the back edge. The back edge releases that value and copies no such
    // cell, so the next round read a freed text. Each such word of the cell, of a cell nested in it
    // and of a list literal in it takes a reference of its own where the cell is built, kept on a
    // list beside the successor until the function returns or hands it on with its result. A part of
    // a loop parameter is left alone: its owner is not released with the round
    // (GRC_NO_MATCHEDPARTINARENALETCELL).
    private void KeepMatchedPartsOfArenaSuccessorLetCells(TcoContext tco, (int[] Temps, TypeRef[] Types) successors)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_MATCHEDPARTINARENALETCELL") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody)
        {
            return;
        }

        for (int i = 0; i < successors.Temps.Length && i < successors.Types.Length; i++)
        {
            TypeRef successorType = Prune(successors.Types[i]);
            if (i >= tco.ParamSlots.Count
                || tco.RuntimeManagedSlotsInOrder.Contains(tco.ParamSlots[i])
                || successorType is not (TypeRef.TNamedType or TypeRef.TList)
                || ContainsUnresolvedLayoutType(successorType, [])
                || DefinitionOf(successors.Temps[i]) is IrInst.AllocAdt or IrInst.Alloc)
            {
                continue;
            }

            foreach (int cell in ArenaCellsBoundToSlotsReaching(successors.Temps[i], tco))
            {
                KeepMatchedPartsOfArenaLetValue(cell, successorType, tco, depth: 0);
            }
        }
    }

    // The arena constructor and list cells a value read out of a local slot may be: every store of the slot
    // is followed, a loop parameter's slot excepted.
    private List<int> ArenaCellsBoundToSlotsReaching(int valueTemp, TcoContext tco)
    {
        List<int> cells = [];
        var visited = new HashSet<int>();
        var pending = new Stack<(int Temp, bool ThroughSlot)>();
        pending.Push((valueTemp, false));
        while (pending.Count > 0 && visited.Count < 64)
        {
            (int temp, bool throughSlot) = pending.Pop();
            if (!visited.Add(temp))
            {
                continue;
            }

            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    pending.Push((borrow.SourceTemp, throughSlot));
                    break;
                case IrInst.LoadLocal load when !tco.ParamSlots.Contains(load.Slot):
                    foreach (IrInst instruction in _inst)
                    {
                        if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
                        {
                            pending.Push((store.Source, true));
                        }
                    }

                    break;
                case IrInst.AllocAdt { RuntimeManaged: false } or IrInst.Alloc { RuntimeManaged: false } when throughSlot:
                    cells.Add(temp);
                    break;
            }
        }

        return cells;
    }

    // One word of the let's value: a cell or a list literal's cell built in the arena is entered, a
    // borrowed or slot-held part is given its reference.
    private void KeepMatchedPartsOfArenaLetValue(int valueTemp, TypeRef type, TcoContext tco, int depth)
    {
        type = Prune(type);
        if (depth > 8 || CanArenaReset(type) || ContainsUnresolvedLayoutType(type, []))
        {
            return;
        }

        int index = _inst.FindLastIndex(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(valueTemp));
        switch (index >= 0 ? _inst[index] : null)
        {
            case IrInst.AllocAdt { RuntimeManaged: false } cell when type is TypeRef.TNamedType named
                && named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == cell.Tag) is { } constructor:
                List<IrInst.SetAdtField> fields = [.. _inst.OfType<IrInst.SetAdtField>().Where(field => field.Ptr == valueTemp && field.FieldIndex < constructor.Arity)];
                foreach (IrInst.SetAdtField field in fields)
                {
                    KeepMatchedPartsOfArenaLetValue(field.Source, InstantiateConstructorParameterType(constructor, field.FieldIndex, named), tco, depth + 1);
                }

                break;
            case IrInst.Alloc { RuntimeManaged: false } when type is TypeRef.TList list:
                List<IrInst.StoreMemOffset> words = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == valueTemp)];
                foreach (IrInst.StoreMemOffset word in words)
                {
                    if (word.OffsetBytes == HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex))
                    {
                        KeepMatchedPartsOfArenaLetValue(word.Source, list.Element, tco, depth + 1);
                    }
                    else if (word.OffsetBytes == HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex))
                    {
                        KeepMatchedPartsOfArenaLetValue(word.Source, list, tco, depth + 1);
                    }
                }

                break;
            case IrInst.Borrow borrow when IsPartMatchedOutsideLoopParameters(borrow.SourceTemp, tco)
                && _keptMatchedPartsOfArenaLetCells.Add((_inst, valueTemp)):
                KeepPartBehindArenaLetCell(index, valueTemp, type);
                break;
            case IrInst.RcDup duplicate when (!duplicate.RuntimeManaged || IsHeldByOwnedCellPartSlot(valueTemp, tco))
                && IsPartMatchedOutsideLoopParameters(duplicate.SourceTemp, tco)
                && _keptMatchedPartsOfArenaLetCells.Add((_inst, valueTemp)):
                ReleaseEarlierRoundOfOwnedHeadSlot(index, valueTemp, type);
                KeepPartBehindArenaLetCell(index, valueTemp, type);
                break;
            // A let handed on from a branch of the body is built as a successor, and its cell
            // retains the part it stores. Nothing releases that reference for a parameter left in
            // the arena: it is the one kept behind the successor, and no second one is taken
            // (GRC_NO_RETAINEDPARTINARENALETCELL). Left alone are a retain some slot already holds (a
            // cell's tail kept in an owned slot, a call's argument retain), which has its owner, and
            // a reference parked until the round knows where the binding goes, which is settled
            // there, kept or released.
            case IrInst.RcDup { RuntimeManaged: true } retained when Environment.GetEnvironmentVariable("GRC_NO_RETAINEDPARTINARENALETCELL") is null
                && !_inst.Exists(instruction => instruction is IrInst.StoreLocal held && held.Source == valueTemp)
                && !CollectsCallArgumentRetain(valueTemp)
                && !IsParkedHeadOfSuccessorLetCell(valueTemp)
                && IsPartMatchedOutsideLoopParameters(retained.SourceTemp, tco)
                && _keptMatchedPartsOfArenaLetCells.Add((_inst, valueTemp)):
                KeepPartBehindArenaLetCell(index, valueTemp, type, retainsPart: false);
                break;
        }
    }

    // A literal's head, or the matched tail of a cell in the let's value (`Ls("n" :: js)(g)`), whose
    // reference an owned slot of the loop holds: the slot's own is one round's, given back before
    // the next is stored, and the cell gets one kept beside the successor
    // (GRC_NO_OWNEDTAILSLOTEARLIERROUND leaves the tail to its slot, which each round stored over).
    private bool IsHeldByOwnedCellPartSlot(int temp, TcoContext tco)
        => IsFreshHeadOwnedBySlot(temp)
            || (Environment.GetEnvironmentVariable("GRC_NO_OWNEDTAILSLOTEARLIERROUND") is null
                && _inst.FindAll(instruction => instruction is IrInst.StoreLocal store && store.Source == temp) is [IrInst.StoreLocal held]
                && _generalRcOwnedSlots.Exists(owned => owned.Slot == held.Slot
                    && ReferenceEquals(owned.Loop, tco)
                    && owned is { Predecessor: false, HandedOwnersOf: < 0, KeptOf: < 0, Type: TypeRef.TList }));

    // The store that bound a pattern's name to a part. Where the matched value is a call's and may be
    // shared, the name's slot is stored again with a reference or a copy of its own of that part,
    // read out of the slot: the binding is the store before those (GRC_NO_SHAREDMATCHFIELDPART
    // looks at the last store only).
    private IrInst.StoreLocal? PartBindingOfSlot(int slot)
    {
        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        IrInst.StoreLocal? binding = Environment.GetEnvironmentVariable("GRC_NO_SHAREDMATCHFIELDPART") is null
            ? stores.FirstOrDefault()
            : stores.LastOrDefault();
        return binding is not null
            && DefinitionOf(binding.Source) is IrInst.GetAdtField or IrInst.LoadMemOffset
            && stores.TrueForAll(store => ReferenceEquals(store, binding) || IsOwnedCopyOfSlotValue(store.Source, slot))
                ? binding
                : null;
    }

    // A retain or a copy of what the slot holds, read back through the slot joining the two.
    private bool IsOwnedCopyOfSlotValue(int temp, int slot)
    {
        if (DefinitionOf(temp) is not IrInst.LoadLocal joined)
        {
            return false;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == joined.Slot)];
        return stores.Count > 0 && stores.TrueForAll(store =>
            DefinitionOf(store.Source) is IrInst.RcDup or IrInst.CopyOutArena or IrInst.CopyOutList or IrInst.CopyOutClosure or IrInst.CallKnown
            && StateMachineTransform.GetUsedTemps(DefinitionOf(store.Source)!).Any(used => DefinitionOf(used) is IrInst.LoadLocal read && read.Slot == slot));
    }

    // A read of a pattern binding's slot whose value was taken out of another value, none of them a
    // loop parameter or a part of one.
    private bool IsPartMatchedOutsideLoopParameters(int temp, TcoContext tco)
    {
        while (DefinitionOf(temp) is IrInst.Borrow alias)
        {
            temp = alias.SourceTemp;
        }

        if (DefinitionOf(temp) is not IrInst.LoadLocal bound
            || tco.ParamSlots.Contains(bound.Slot)
            || PartBindingOfSlot(bound.Slot) is not { } binding)
        {
            return false;
        }

        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(binding.Source);
        while (pending.Count > 0)
        {
            int current = pending.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            if (visited.Count > 64)
            {
                return false;
            }

            switch (DefinitionOf(current))
            {
                case IrInst.GetAdtField part:
                    pending.Push(part.Ptr);
                    break;
                case IrInst.LoadMemOffset part:
                    pending.Push(part.BasePtr);
                    break;
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.RcDup duplicate:
                    pending.Push(duplicate.SourceTemp);
                    break;
                case IrInst.LoadLocal load when tco.ParamSlots.Contains(load.Slot):
                    return false;
                case IrInst.LoadLocal load:
                    foreach (IrInst instruction in _inst)
                    {
                        if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
                        {
                            pending.Push(store.Source);
                        }
                    }

                    break;
            }
        }

        return true;
    }

    // The slot owning a literal head's reference is given back where the function returns. A round
    // that leaves through the back edge with the slot still full is followed by a round storing over
    // it: the reference of the earlier round is released before the head of this one is stored. A
    // slot the back edge emptied holds nothing (GRC_NO_OWNEDHEADSLOTEARLIERROUND).
    private void ReleaseEarlierRoundOfOwnedHeadSlot(int definitionIndex, int headTemp, TypeRef type)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEDHEADSLOTEARLIERROUND") is not null
            || _inst.Find(instruction => instruction is IrInst.StoreLocal store && store.Source == headTemp) is not IrInst.StoreLocal owned)
        {
            return;
        }

        int emitted = _inst.Count;
        int earlierTemp = NewTemp();
        Emit(new IrInst.LoadLocal(earlierTemp, owned.Slot));
        string doneLabel = NewLabel("owned_head_slot_earlier_round_none");
        EmitSkipUnlessReferenceCounted(earlierTemp, doneLabel);
        EmitRuntimeManagedTcoSourceChildDrop(earlierTemp, Prune(type));
        EmitStoreZero(owned.Slot);
        Emit(new IrInst.Label(doneLabel));
        List<IrInst> release = _inst.GetRange(emitted, _inst.Count - emitted);
        _inst.RemoveRange(emitted, release.Count);
        _inst.InsertRange(definitionIndex + 1, release);
    }

    // The reference and its keep stand right behind the word's own instruction, in the arm that
    // builds the cell.
    private void KeepPartBehindArenaLetCell(int definitionIndex, int partTemp, TypeRef type, bool retainsPart = true)
    {
        int emitted = _inst.Count;
        string doneLabel = NewLabel("matched_part_of_arena_let_cell_none");
        EmitSkipUnlessReferenceCounted(partTemp, doneLabel);
        int retainedTemp = partTemp;
        if (retainsPart)
        {
            retainedTemp = NewTemp();
            Emit(new IrInst.RcDup(retainedTemp, partTemp, RuntimeManaged: true));
        }

        KeepOwnerBehindArenaValue(retainedTemp, type, retainedTemp);
        Emit(new IrInst.Label(doneLabel));
        List<IrInst> keep = _inst.GetRange(emitted, _inst.Count - emitted);
        _inst.RemoveRange(emitted, keep.Count);
        _inst.InsertRange(definitionIndex + 1, keep);
    }
}
