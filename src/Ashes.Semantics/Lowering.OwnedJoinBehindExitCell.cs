namespace Ashes.Semantics;

// An arena cell storing the value of a match or an if (`[st, match st with | Two(s, _) -> Name(s) |
// o -> o]`) that is copied onto the counted heap, in a loop's exit result or as an element of a
// counted tuple: an arm that built its value on the counted heap, or copied it there for the join,
// hands the cell a reference, and the arena cell gives nothing up. The copy takes a reference of its
// own, so the arm's goes into an owned slot, empty on every other way to the cell, and is released
// behind the copy (GRC_NO_OWNEDJOINBEHINDEXITCELL).
public sealed partial class Lowering
{
    private static bool OwnedJoinBehindExitCellEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDJOINBEHINDEXITCELL") is null;

    private void KeepOwnedJoinsBehindExitCells(int bodyTemp, TcoContext? tco)
        => _generalRcOwnedSlots.AddRange(OwnedJoinsOfCopiedCells(bodyTemp, tco));

    private void ReleaseOwnedJoinsBehindElementCopy(int elementTemp)
        => EmitGeneralRcOwnedSlotDrops(OwnedJoinsOfCopiedCells(elementTemp, _tcoCtx));

    // A slot for each part of the copied value's cells that some arm hands a reference of its own.
    private List<GeneralRcOwnedSlot> OwnedJoinsOfCopiedCells(int valueTemp, TcoContext? tco)
    {
        List<GeneralRcOwnedSlot> slots = [];
        if (tco is null || !ExitCellsReachedThroughLetEnabled || !OwnedJoinBehindExitCellEnabled)
        {
            return slots;
        }

        HashSet<int> parameterSlots = [.. tco.ParamSlots];
        ResultCellReach reach = new(_inst, parameterSlots);
        foreach (int part in CellsOnlyTheResultHolds(reach, valueTemp, parameterSlots).SelectMany(reach.PartsOf).Distinct().ToList())
        {
            int read = _inst.FindLastIndex(instruction => instruction is IrInst.LoadLocal load && load.Target == part);
            if (read < 0
                || TempUseCount(part, read) != 1
                || _inst[read] is not IrInst.LoadLocal { Slot: var joinSlot }
                || !IsReadOnce(joinSlot)
                || _tempOwnershipFacts.GetValueOrDefault(part)?.Type is not { } type
                || !IsKeptOwnerReleasableType(type))
            {
                continue;
            }

            List<IrInst.StoreLocal> owned = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == joinSlot && MovesOwnReference(store.Source, 0))];
            if (owned.Count > 0 && KeepArmValues(owned, tco.BodyLabel) is >= 0 and int ownedSlot)
            {
                slots.Add(new GeneralRcOwnedSlot(ownedSlot, Prune(type), Loop: null, Branches: []));
            }
        }

        return slots;
    }

    private int KeepArmValues(List<IrInst.StoreLocal> arms, string bodyLabel)
    {
        int start = _inst.FindIndex(instruction => instruction is IrInst.Label label && string.Equals(label.Name, bodyLabel, StringComparison.Ordinal));
        if (start < 0)
        {
            return -1;
        }

        int ownedSlot = NewLocal();
        foreach (IrInst.StoreLocal arm in arms)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, arm));
            _inst.Insert(index + 1, new IrInst.StoreLocal(ownedSlot, arm.Source));
            ShiftRecordedInstructionIndices(index, 1);
        }

        int zeroTemp = NewTemp();
        _inst.InsertRange(start + 1, [new IrInst.LoadConstInt(zeroTemp, 0), new IrInst.StoreLocal(ownedSlot, zeroTemp)]);
        ShiftRecordedInstructionIndices(start, 2);
        return ownedSlot;
    }

    // Whether the value was made with a reference that only the one store reading it hands on: a
    // retain, a counted cell or a copy, or a slot read once that holds nothing else.
    private bool MovesOwnReference(int temp, int depth)
    {
        int index = _inst.FindLastIndex(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
        switch (index >= 0 && depth < 16 ? _inst[index] : null)
        {
            case IrInst.RcDup { RuntimeManaged: true }:
                return TempUseCount(temp, index) == 1;
            case IrInst.Alloc { RuntimeManaged: true } or IrInst.AllocAdt { RuntimeManaged: true, FieldCount: > 0 } or IrInst.CopyOutArena { RuntimeManaged: true } or IrInst.CopyOutList { RuntimeManaged: true }:
                return IsStoredOnlyInOneSlot(temp);
            case IrInst.LoadLocal load when TempUseCount(temp, index) == 1 && IsReadOnce(load.Slot):
                List<int> stored = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).Select(store => store.Source)];
                return stored.Count > 0 && stored.TrueForAll(source => MovesOwnReference(source, depth + 1));
            default:
                return false;
        }
    }

    private bool IsStoredOnlyInOneSlot(int temp)
        => _inst.Count(instruction => instruction is IrInst.StoreLocal store && store.Source == temp) == 1
            && !_inst.Exists(instruction => instruction switch
            {
                IrInst.StoreMemOffset store => store.Source == temp,
                IrInst.SetAdtField field => field.Source == temp,
                IrInst.RcDrop drop => drop.SourceTemp == temp,
                _ => false,
            });
}
