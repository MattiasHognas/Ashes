namespace Ashes.Semantics;

// A let whose result is an arena constructor cell that took a reference to the let's owned value
// (`let tag = tagOf(n) in Held(tag)((v, 1))`, the type of more than one constructor) copies the
// cell onto the reference-counted heap on the way out, and the copy takes a reference of its own to
// each counted field. The reference the arena cell took stayed with a cell nothing releases: one
// leaked value for each call. Once the copy is made, the references the cell took for the transfer
// are released, as they are behind the copy of a constructor stored into a counted parent
// (GRC_NO_COPIEDARENACELLRETAINS).
public sealed partial class Lowering
{
    private void ReleaseRetainsOfCopiedArenaCell(int cellValueTemp, int copiedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COPIEDARENACELLRETAINS") is not null
            || copiedTemp == cellValueTemp)
        {
            return;
        }

        int cell = SoleArenaCellOf(cellValueTemp, allowRecord: true);
        if (cell >= 0 && !HoldsFieldAnOwnedSlotReleases(cell))
        {
            ReleaseNormalizedHeadConstructorDuplicates(cell);
        }
        else if (cell < 0)
        {
            ReleaseRetainsOfJoinedArenaCells(cellValueTemp);
        }
    }

    // A let whose result joins several values (`let tag = tagOf(n) in if n % 2 == 0 then Empty else
    // Held(tag)((v, 1))`): which cell the copy was made of is known when it runs. The reference each
    // cell took is kept in a slot of its own from where it was taken, empty on the other arms, and
    // released behind the copy (GRC_NO_JOINEDARENACELLRETAINS).
    private void ReleaseRetainsOfJoinedArenaCells(int joinedTemp)
        => EmitReleaseOfKeptRetains(KeepRetainsOfJoinedArenaCells(joinedTemp));

    // Beside an arm whose cell is counted from the start (`| 1 -> Held(tag)(("w", 2)) | _ ->
    // Held("x")((tag, 2))`) an arena value is copied on its own arm: the references its cell took, or
    // the cells a choice inside the arm built, are released there, behind the copy.
    private void ReleaseRetainsBehindArmCopy(int storeIndex, List<CopiedCellRetain> retains)
    {
        if (storeIndex < 0 || retains.Count == 0)
        {
            return;
        }

        int from = _inst.Count;
        EmitReleaseOfKeptRetains(retains);
        List<IrInst> emitted = _inst.GetRange(from, _inst.Count - from);
        _inst.RemoveRange(from, emitted.Count);
        _inst.InsertRange(storeIndex + 1, emitted);
        ShiftRecordedInstructionIndices(storeIndex, emitted.Count);
    }

    // A reference a copied cell took: in a slot of its own, empty where the cell was not built, or,
    // where the copy is made on the arm that builds the cell, the temp itself.
    private readonly record struct CopiedCellRetain(int Slot, TypeRef Type, int ArmTemp = -1, CopiedCellPart Part = CopiedCellPart.Reference, IReadOnlyList<ReferenceField>? Fields = null);

    private enum CopiedCellPart
    {
        // A reference the cell took, or a counted value only it holds.
        Reference,

        // A pattern owner's duplicate, which is a reference once its owner is placed.
        Marker,

        // An arena list each head of which is a reference, or a constructor whose Fields are.
        ListOfReferences,
    }

    // The slots keeping the references the cells among the joined values took. One read from a loop's
    // parameter is the loop's to withdraw.
    private List<CopiedCellRetain> KeepRetainsOfJoinedArenaCells(int joinedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_JOINEDARENACELLRETAINS") is not null)
        {
            return [];
        }

        HashSet<int> parameterSlots = _tcoCtx is { } tco ? [.. tco.ParamSlots] : [];
        List<CopiedCellRetain> kept = [];
        foreach (int cell in ArenaCellsJoinedInto(joinedTemp).Where(cell => IsHeldByJoinAlone(cell) && !HoldsFieldAnOwnedSlotReleases(cell)))
        {
            foreach (int source in _inst.OfType<IrInst.SetAdtField>().Where(field => field.Ptr == cell).Select(field => field.Source).ToList())
            {
                if (ConstructorTransferDuplicates.TryGetValue(source, out TypeRef? type)
                    && !(DefinitionOf(source) is IrInst.RcDup retain && ReadsLoopParameter(retain.SourceTemp, parameterSlots)))
                {
                    ConstructorTransferDuplicates.Remove(source);
                    kept.Add(new CopiedCellRetain(KeepRetainInSlot(source), type));
                }
            }

            KeepRetainsOfListsInArenaCell(cell, cell == joinedTemp, parameterSlots, kept);
        }

        return kept;
    }

    private int KeepRetainInSlot(int retainedTemp)
    {
        int definition = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(retainedTemp));
        int retainSlot = NewLocal();
        _inst.Insert(definition + 1, new IrInst.StoreLocal(retainSlot, retainedTemp) { Location = _inst[definition].Location });
        ShiftRecordedInstructionIndices(definition, 1);
        return retainSlot;
    }

    private void EmitReleaseOfKeptRetains(List<CopiedCellRetain> retains)
    {
        foreach ((int slot, TypeRef type, int armTemp, CopiedCellPart part, IReadOnlyList<ReferenceField>? fields) in retains)
        {
            if (armTemp >= 0)
            {
                EmitReleaseOfPartBuiltOnTheArm(armTemp, type, part, fields);
                continue;
            }

            string absentLabel = NewLabel("joined_cell_retain_absent");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, slot));
            EmitSkipUnlessPresent(heldTemp, absentLabel);
            EmitRuntimeManagedChildDrop(heldTemp, type);
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(slot, zeroTemp));
            Emit(new IrInst.Label(absentLabel));
        }
    }

    private void EmitReleaseOfPartBuiltOnTheArm(int temp, TypeRef type, CopiedCellPart part, IReadOnlyList<ReferenceField>? fields)
    {
        switch (part)
        {
            case CopiedCellPart.ListOfReferences:
                EmitReleaseOfArenaListHeads(temp, type, fields);
                break;
            case CopiedCellPart.Marker:
                ReleaseNormalizedPatternOwnerDuplicate(temp, type);
                break;
            default:
                EmitRuntimeManagedChildDrop(temp, type);
                break;
        }
    }

    // A cell whose fields are filled and which is then stored in one slot read once: the joined value
    // is the only holder of it. The join's own read is not emitted yet when its arms are settled.
    private bool IsHeldByJoinAlone(int cell)
    {
        int slot = -1;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.SetAdtField field && field.Ptr == cell && field.Source != cell)
            {
                continue;
            }

            if (instruction is IrInst.StoreLocal store && store.Source == cell && slot < 0)
            {
                slot = store.Slot;
            }
            else if (StateMachineTransform.GetUsedTemps(instruction).Contains(cell))
            {
                return false;
            }
        }

        return slot >= 0 && ReadOnceAtMost(slot);
    }

    private bool ReadOnceAtMost(int slot)
        => _inst.Count(instruction => instruction is IrInst.LoadLocal load && load.Slot == slot) <= 1;

    // The arena constructor cells among the values stored into the joined value's slot, or into the
    // slot of a join inside it, each slot read by the join around it alone.
    private List<int> ArenaCellsJoinedInto(int joinedTemp)
    {
        List<int> cells = [];
        HashSet<int> visited = [];
        Stack<int> pending = new([joinedTemp]);
        while (pending.TryPop(out int temp))
        {
            if (!visited.Add(temp))
            {
                continue;
            }

            switch (DefinitionOf(temp))
            {
                case IrInst.AllocAdt { RuntimeManaged: false }:
                    cells.Add(temp);
                    break;
                case IrInst.LoadLocal load when ReadOnceAtMost(load.Slot):
                    foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot))
                    {
                        pending.Push(store.Source);
                    }

                    break;
            }
        }

        return cells;
    }

    // A reference the cell took that an owned slot holds as well (a type of one constructor) is
    // released with that slot.
    private bool HoldsFieldAnOwnedSlotReleases(int cell)
        => _inst.Exists(instruction => instruction is IrInst.SetAdtField field
            && field.Ptr == cell
            && StoredIntoOwnedSlot(field.Source));
}
