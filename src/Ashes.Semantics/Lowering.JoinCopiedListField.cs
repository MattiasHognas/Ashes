namespace Ashes.Semantics;

/// <summary>
/// An arm of a join building an arena constructor over a list literal of parts it matched
/// (<c>if c then st else Box([s])</c>, <c>Box([(s, js)])</c>). The arm's value is copied onto the
/// reference-counted heap in place, and the copy takes references of its own to the literal's heads.
/// Those the constructor took for its fields are released behind the copy, but the ones the literal's
/// cells took, and a counted pair built right there as a head, stayed with cells nothing releases: one
/// retain, or one pair with its parts, for each such value
/// (<c>GRC_NO_JOINCOPIEDLISTFIELD</c>).
/// </summary>
public sealed partial class Lowering
{
    // The literals among the fields of the arena constructor an arm stores, the join its only holder.
    private List<(int Cell, TypeRef.TList Type)> ListLiteralsOfJoinedConstructor(int joinedTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_JOINCOPIEDLISTFIELD") is not null
            || resultType is not TypeRef.TNamedType named
            || DefinitionOf(joinedTemp) is not IrInst.AllocAdt { RuntimeManaged: false } cell
            || named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == cell.Tag) is not { } constructor
            || !IsHeldByJoinAlone(joinedTemp))
        {
            return [];
        }

        List<(int Cell, TypeRef.TList Type)> literals = [];
        foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, constructor))
        {
            if (Prune(child.Type) is TypeRef.TList list
                && !ContainsUnresolvedLayoutType(list, [])
                && ConstructionFieldSource(joinedTemp, child.Index) is int stored
                && IsArenaListCellAllocation(stored)
                && !IsCopiedConsCellWithReleasedRetains(stored)
                && IsStoredOnlyInConstructor(stored, joinedTemp))
            {
                literals.Add((stored, list));
            }
        }

        return literals;
    }

    private bool IsStoredOnlyInConstructor(int listCell, int constructorCell)
        => _inst.TrueForAll(instruction => !StateMachineTransform.GetUsedTemps(instruction).Contains(listCell)
            || (instruction is IrInst.StoreMemOffset store && store.BasePtr == listCell && store.Source != listCell)
            || (instruction is IrInst.SetAdtField field && field.Ptr == constructorCell));

    private void ReleaseListLiteralsBehindArmCopy(int storeIndex, List<(int Cell, TypeRef.TList Type)> literals)
    {
        if (storeIndex < 0 || literals.Count == 0)
        {
            return;
        }

        int from = _inst.Count;
        foreach ((int cell, TypeRef.TList type) in literals)
        {
            ReleaseCopiedConsChainRetains(cell, type, joinedField: true);
        }

        List<IrInst> emitted = _inst.GetRange(from, _inst.Count - from);
        _inst.RemoveRange(from, emitted.Count);
        _inst.InsertRange(storeIndex + 1, emitted);
        ShiftRecordedInstructionIndices(storeIndex, emitted.Count);
    }

    // A head built right there: a counted tuple only the cell holds goes with its cell, and an arena
    // constructor (`Box([Some(s)])`) was copied with the literal and leaves the retains of its fields.
    private void ReleaseHeadBuiltForCopiedCell(int headTemp, TypeRef headType)
    {
        if (IsFreshHeadOwnedBySlot(headTemp))
        {
            return;
        }

        switch (DefinitionOf(headTemp))
        {
            case IrInst.Alloc { RuntimeManaged: true } when IsStoredOnceInCell(headTemp):
                EmitRuntimeManagedChildDrop(headTemp, headType);
                break;
            case IrInst.AllocAdt { RuntimeManaged: false } when IsStoredOnceInCell(headTemp):
                ReleaseNormalizedHeadConstructorDuplicates(headTemp, exceptKept: true);
                break;
        }
    }

    private bool IsStoredOnceInCell(int temp)
    {
        int stores = 0;
        foreach (IrInst instruction in _inst)
        {
            if (!StateMachineTransform.GetUsedTemps(instruction).Contains(temp)
                || (instruction is IrInst.StoreMemOffset part && part.BasePtr == temp && part.Source != temp)
                || (instruction is IrInst.SetAdtField field && field.Ptr == temp && field.Source != temp))
            {
                continue;
            }

            if (instruction is not IrInst.StoreMemOffset store || store.Source != temp)
            {
                return false;
            }

            stores++;
        }

        return stores == 1;
    }
}
