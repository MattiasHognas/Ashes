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

        int headOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex);
        int tailOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
        for (int hops = 0; hops < ListHeadCellWalkLimit && listTemp is int cell; hops++)
        {
            if (SingleReadSource(cell) is not int listCell
                || DefinitionOf(listCell) is not IrInst.Alloc { RuntimeManaged: false })
            {
                return;
            }

            if (ConstructionWordSource(listCell, headOffset) is int stored
                && IsMovedInChild(stored)
                && SingleReadSource(stored) is int head
                && DefinitionOf(head) is IrInst.AllocAdt { RuntimeManaged: false })
            {
                NameCellCopiedWithoutRelease(head);
            }

            listTemp = ConstructionWordSource(listCell, tailOffset);
        }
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
