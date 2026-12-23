namespace Ashes.Semantics;

// The copy a counted parameter takes of a named successor releases a child of the dying cell only
// when the cell is known to hold a reference of its own to it: a retain taken for the field, one the
// lifetime placement takes for it, or a value produced for it that no slot, `let` or parameter
// holds. Everything else is borrowed (GRC_NO_PROVENSUCCESSORCHILD).
public sealed partial class Lowering
{
    private static bool ProvenSuccessorChildRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PROVENSUCCESSORCHILD") is null;

    private bool CellHoldsReferenceOfItsOwn(int storedTemp, HashSet<int> parameterSlots, HashSet<int> visited)
    {
        if (!visited.Add(storedTemp))
        {
            return true;
        }

        if (IsHeldByOwnedSlot(storedTemp) || IsUnrealizedConstructionRetain(storedTemp) || IsBareFieldRead(storedTemp))
        {
            return false;
        }

        int index = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(storedTemp));
        return index >= 0 && _inst[index] switch
        {
            IrInst.RcDup duplicate => duplicate.RuntimeManaged,
            IrInst.LoadLocal when PendingFieldRetainFlagIndex(index) is not null => true,
            IrInst.LoadLocal load => SlotGivesTheCellAReference(load.Slot, parameterSlots, visited),
            IrInst.Borrow borrow => CellHoldsReferenceOfItsOwn(borrow.SourceTemp, parameterSlots, visited),
            IrInst.LoadEnv => false,
            _ => true,
        };
    }

    // A successor written in the call (`loop(i + 1)(Two(label)(names))`, both captured from the
    // function around the loop) stores the capture itself: the closure's environment owns it, and
    // the cell took no reference (GRC_NO_CAPTUREDSUCCESSORCHILD).
    private bool IsCapturedChild(int storedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDSUCCESSORCHILD") is not null)
        {
            return false;
        }

        switch (DefinitionOf(storedTemp))
        {
            case IrInst.LoadEnv:
                return true;
            case IrInst.Borrow borrow:
                return IsCapturedChild(borrow.SourceTemp);
            case IrInst.LoadLocal load:
                List<int> sources = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).Select(store => store.Source)];
                return sources.Count == 1 && DefinitionOf(sources[0]) is IrInst.LoadEnv;
            default:
                return false;
        }
    }

    // A slot whose owner's drop the lifetime placement still has to place keeps its own reference, and
    // the placement takes another for a cell that reaches the copy of a back edge. A slot nothing
    // releases, read into this one field, hands its value over. The back edge is emitted before the
    // rest of the body, so the slot's drops and reads are looked up in the whole of it.
    private bool SlotGivesTheCellAReference(int slot, HashSet<int> parameterSlots, HashSet<int> visited)
    {
        if (parameterSlots.Contains(slot))
        {
            return false;
        }

        IReadOnlyList<IrInst> body = _splicedBody ?? _inst;
        if (body.Any(instruction => instruction is IrInst.RcDrop { RuntimeManaged: true } drop && drop.OwnerSlot == slot))
        {
            return true;
        }

        List<int> sources = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Select(store => store.Source)];
        return body.Count(instruction => instruction is IrInst.LoadLocal read && read.Slot == slot) == 1
            && sources.Count > 0
            && sources.TrueForAll(source => CellHoldsReferenceOfItsOwn(source, parameterSlots, visited));
    }
}
