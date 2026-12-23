namespace Ashes.Semantics;

/// <summary>
/// An arena tuple holding a counted value of a type with a function field beside an element the
/// reference-counted heap cannot take (<c>(viaField(n), r)</c>, <c>r</c> a parameter). The value has
/// no complete arena copy, so the tuple keeps it with the reference it was built with, or one taken
/// for it, and an arena tuple releases nothing. That reference goes to an owned slot of the
/// function, as a fresh field of an arena constructor cell does: the return releases it behind a
/// result it does not reach, and settles it with one it does (<c>GRC_NO_ARENATUPLEKEPTREFERENCE</c>).
/// A loop's tuple may be carried into the next iteration: only one that replaces a parameter gets
/// the slot, with the earlier turn's value released at the back edge
/// (<see cref="ReplacedTupleEntryOf"/>); any other is left as it was.
/// </summary>
public sealed partial class Lowering
{
    private static bool ArenaTupleKeptReferenceEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLEKEPTREFERENCE") is null;

    // A value that is no such cell itself but holds some (a list of them, built by a call for a pair
    // whose other part the function does not know: `(first, cells(4)([]))`) has no complete arena
    // copy either, and stayed in the tuple with the reference it came with
    // (GRC_NO_ARENATUPLEHOLDERLISTKEPT).
    private bool IsKeptValueWithoutArenaCopy(TypeRef type, bool keepsReference)
        => !keepsReference
            && Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLEHOLDERLISTKEPT") is null
            && !EmitDeepCopyIsComplete(type);

    private void HandArenaTupleReferenceToOwnedSlot(int elementTemp, TypeRef type, bool keepsReference, Ashes.Frontend.Expr.TupleLit? tuple, int element)
    {
        if (!ArenaTupleKeptReferenceEnabled || (!keepsReference && EmitDeepCopyIsComplete(type)))
        {
            return;
        }

        ReplacedCellEntry? replaced = keepsReference ? null : ReplacedTupleEntryOf(tuple, element);
        bool inLoop = _tcoCtx is not null || _generalRcBackEdgeLoop is not null;
        if (replaced is null && (inLoop || !(RequestsClosureHolderResult(type) || IsKeptValueWithoutArenaCopy(type, keepsReference))))
        {
            return;
        }

        int ownedSlot = NewLocal();
        // A part the back edge left to a successor (the tuple written again around it, shifted into
        // a second parameter, or not handed on in this turn) is kept for the return when the next
        // one replaces it, as a replaced cell's field is (GRC_NO_REPLACEDTUPLEELEMENTKEPT).
        TypeRef? keptType = Environment.GetEnvironmentVariable("GRC_NO_REPLACEDTUPLEELEMENTKEPT") is null ? type : null;
        int predecessorSlot = SaveReplacedCellField(replaced, ownedSlot, keptType);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        string arenaLabel = NewLabel("arena_tuple_element_not_counted");
        EmitSkipUnlessReferenceCounted(elementTemp, arenaLabel);
        Emit(new IrInst.StoreLocal(ownedSlot, elementTemp));
        Emit(new IrInst.Label(arenaLabel));
        RegisterGeneralRcOwnedSlot(ownedSlot, type);
        NoteReplacedCellPredecessor(replaced, predecessorSlot, ownedSlot, type);
        if (replaced is not null)
        {
            NoteSlotHeldFieldValue(elementTemp);
        }
    }
}
