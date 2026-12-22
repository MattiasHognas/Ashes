namespace Ashes.Semantics;

/// <summary>
/// A successor `let`'s cell whose tuple field is written as the name of a tuple its own `let`
/// bound (`| Full((s, k)) -> let t = (s, k + 1) in Full(t)`) stores a borrow of that let's slot.
/// The back edge's copy already resolves it to the arena tuple and releases the references its
/// elements hold (GRC_NO_ARENATUPLELETELEMENT); every other way out of the successor `let` (an exit
/// `if n == 1 then next else ..`, another back edge) refused the cell for that borrow, so the
/// tuple's elements kept their references for the rest of the program. The borrow is accepted as
/// an owned child when it resolves to such a tuple whose every heap element is a reference of its
/// own (GRC_NO_SUCCESSORLETCELLLETTUPLE).
/// </summary>
public sealed partial class Lowering
{
    private static bool SuccessorLetCellLetTupleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETCELLLETTUPLE") is null;

    private bool IsOwnedLetBoundArenaTupleChild(int stored, TypeRef childType, HashSet<int> parameterSlots)
        => SuccessorLetCellLetTupleEnabled
            && ArenaTupleChildElementReleaseEnabled
            && Prune(childType) is TypeRef.TTuple tuple
            && LetBoundTupleOrSelf(stored, parameterSlots) is int tupleTemp
            && tupleTemp != stored
            && FindLastInstruction(instruction => instruction is IrInst.Alloc { RuntimeManaged: false } built && built.Target == tupleTemp) >= 0
            && ArenaTupleStoresOwnedElements(tupleTemp, tuple);
}
