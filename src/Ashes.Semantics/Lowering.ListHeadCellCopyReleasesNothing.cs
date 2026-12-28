namespace Ashes.Semantics;

// The releasing copy of a successor leaves a list field to the list's own copy, which reads each
// record out of its list cell and copies it without seeing its construction: it takes a reference
// of its own to every child and releases none for the cell (`(state with bindings = Binding(name =
// name, ..) :: state.bindings)`, `name` a binding of the round). Lifetime placement, seeing the
// successor's copy, took it for one that releases the children of every cell and made the store of
// the binding into the record retain: one reference of the binding left behind at every round. A
// record this function builds in the arena as the head of an arena list cell of such a field, and
// hands to nothing else, is named to placement, where a store into it borrows the binding's owner
// until the copy has read the field (GRC_NO_LISTHEADCELLCOPYRELEASESNOTHING).
public sealed partial class Lowering
{
    private const int ListHeadCellWalkLimit = 64;

    private void NoteListHeadCellsCopiedWithoutRelease(int? listTemp, TypeRef childType)
    {
        if (!RuleSwitches.LISTHEADCELLCOPYRELEASESNOTHING
            || !ConstructedFieldChildRetainEnabled
            || Prune(childType) is not TypeRef.TList { Element: var element }
            || Prune(element) is not TypeRef.TNamedType)
        {
            return;
        }

        int tailOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
        List<IrInst.LoadLocal>? sharedHeadReads = null;
        List<int>? otherArms = null;
        for (int hops = 0; hops < ListHeadCellWalkLimit; hops++)
        {
            if (listTemp is not int cell)
            {
                if (otherArms is not { Count: > 0 })
                {
                    break;
                }

                listTemp = otherArms[^1];
                otherArms.RemoveAt(otherArms.Count - 1);
                continue;
            }

            if (SingleReadSource(cell) is not int listCell)
            {
                listTemp = null;
                if (ArmResultSources(cell) is { } arms)
                {
                    (otherArms ??= []).AddRange(arms);
                }

                continue;
            }

            if (DefinitionOf(listCell) is not IrInst.Alloc { RuntimeManaged: false })
            {
                listTemp = null;
                continue;
            }

            NoteListCellHead(listCell, ref sharedHeadReads);
            listTemp = ConstructionWordSource(listCell, tailOffset);
        }

        if (sharedHeadReads is not null)
        {
            NameLetBoundHeadsReadOnlyByTheList(sharedHeadReads);
        }
    }

    // Names the arena record a list cell holds as its head, or keeps the slot read that heads it for
    // the records a `let` binds.
    private void NoteListCellHead(int listCell, ref List<IrInst.LoadLocal>? sharedHeadReads)
    {
        int headOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex);
        if (ConstructionWordSource(listCell, headOffset) is not int stored || !IsMovedInChild(stored))
        {
            return;
        }

        if (SingleReadSource(stored) is int head)
        {
            if (DefinitionOf(head) is IrInst.AllocAdt { RuntimeManaged: false })
            {
                NameCellCopiedWithoutRelease(head);
            }
        }
        else if (RuleSwitches.LETBOUNDLISTHEADCELLCONSEDAGAIN
            && DefinitionOf(stored) is IrInst.Borrow borrow
            && IsMovedInChild(borrow.SourceTemp)
            && DefinitionOf(borrow.SourceTemp) is IrInst.LoadLocal read)
        {
            (sharedHeadReads ??= []).Add(read);
        }
    }

    // A record bound by a `let` and consed more than once into the list (`let b = Binding(name =
    // name, ..) in b :: b :: state.bindings`): its slot is read once for every cell it heads. The
    // list's copy takes its own references for each of those cells and releases none, exactly as for
    // one cell, so the record is named when its slot is written once, with the arena record, and
    // every read of the slot besides the `let`'s own scope-end release is the head of a cell of this
    // list (GRC_NO_LETBOUNDLISTHEADCELLCONSEDAGAIN).
    private void NameLetBoundHeadsReadOnlyByTheList(List<IrInst.LoadLocal> headReads)
    {
        foreach (IrInst.LoadLocal headRead in headReads)
        {
            int stores = 0;
            int source = -1;
            bool onlyHeads = true;
            foreach (IrInst instruction in _inst)
            {
                if (instruction is IrInst.StoreLocal store && store.Slot == headRead.Slot)
                {
                    stores++;
                    source = store.Source;
                }
                else if (instruction is IrInst.LoadLocal other
                    && other.Slot == headRead.Slot
                    && !IsLetOwnerReleaseRead(other)
                    && !headReads.Contains(other)
                    && !IsFieldProjectionRead(other))
                {
                    onlyHeads = false;
                    break;
                }
            }

            if (onlyHeads
                && stores == 1
                && SingleReadSource(source) is int head
                && DefinitionOf(head) is IrInst.AllocAdt { RuntimeManaged: false })
            {
                NameCellCopiedWithoutRelease(head);
            }
        }
    }

    // The values the arms of a `match` or `if` leave in the slot a temp reads (`(state with bindings =
    // match .. with | .. -> state.bindings | .. -> Binding(..) :: state.bindings)`): a slot written
    // once by each arm and read once, where the arms join. The list is the one of whichever arm ran,
    // so the cells of every arm are cells of the field (GRC_NO_LISTHEADCELLBEHINDARMS).
    private List<int>? ArmResultSources(int temp)
    {
        if (!RuleSwitches.LISTHEADCELLBEHINDARMS)
        {
            return null;
        }

        while (DefinitionOf(temp) is IrInst.Borrow borrow)
        {
            temp = borrow.SourceTemp;
        }

        if (DefinitionOf(temp) is not IrInst.LoadLocal load)
        {
            return null;
        }

        List<int> sources = [];
        int loads = 0;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
            {
                sources.Add(store.Source);
            }
            else if (instruction is IrInst.LoadLocal other && other.Slot == load.Slot)
            {
                loads++;
            }
        }

        return loads == 1 && sources.Count <= ListHeadCellWalkLimit ? sources : null;
    }

    // A read of a slot that only projects fields out of the record it holds (`b.name`): it takes the
    // record nowhere, so the record is still handed to nothing but the list
    // (GRC_NO_LETBOUNDLISTHEADCELLPROJECTED).
    private bool IsFieldProjectionRead(IrInst.LoadLocal read)
    {
        if (!RuleSwitches.LETBOUNDLISTHEADCELLPROJECTED)
        {
            return false;
        }

        bool projected = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.GetAdtField projection && projection.Ptr == read.Target)
            {
                projected = true;
            }
            else if (StateMachineTransform.GetUsedTemps(instruction).Contains(read.Target))
            {
                return false;
            }
        }

        return projected;
    }

    // The value a temp reads: itself, or what a borrow or a slot written once and read once holds.
    private int? SingleReadSource(int temp)
    {
        for (int hops = 0; hops < ListHeadCellWalkLimit; hops++)
        {
            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    break;
                case IrInst.LoadLocal load:
                    int stores = 0;
                    int loads = 0;
                    int source = -1;
                    foreach (IrInst instruction in _inst)
                    {
                        if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
                        {
                            stores++;
                            source = store.Source;
                        }
                        else if (instruction is IrInst.LoadLocal other && other.Slot == load.Slot && !IsLetOwnerReleaseRead(other))
                        {
                            loads++;
                        }
                    }

                    if (stores != 1 || loads != 1)
                    {
                        return null;
                    }

                    temp = source;
                    break;
                default:
                    return temp;
            }
        }

        return null;
    }

    // The read a `let` makes of its own slot where its scope ends, for the release of the arena cell
    // it binds (`let b = Binding(name = name, ..) in b :: state.bindings`): the release frees nothing
    // of an arena cell and hands the value to nobody, so the slot is still read once
    // (GRC_NO_LETBOUNDLISTHEADCELL).
    private bool IsLetOwnerReleaseRead(IrInst.LoadLocal read)
    {
        if (!RuleSwitches.LETBOUNDLISTHEADCELL)
        {
            return false;
        }

        bool released = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.RcDrop { RuntimeManaged: false } drop && drop.SourceTemp == read.Target && drop.OwnerSlot == read.Slot)
            {
                released = true;
            }
            else if (StateMachineTransform.GetUsedTemps(instruction).Contains(read.Target))
            {
                return false;
            }
        }

        return released;
    }
}
