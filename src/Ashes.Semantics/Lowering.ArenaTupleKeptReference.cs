namespace Ashes.Semantics;

/// <summary>
/// An arena tuple holding a counted value of a type with a function field beside an element the
/// reference-counted heap cannot take (<c>(viaField(n), r)</c>, <c>r</c> a parameter). The value has
/// no complete arena copy, so the tuple keeps it with the reference it was built with, or one taken
/// for it, and an arena tuple releases nothing. That reference goes to an owned slot of the
/// function, as a fresh field of an arena constructor cell does: the return releases it behind a
/// result it does not reach, and settles it with one it does (<c>GRC_NO_ARENATUPLEKEPTREFERENCE</c>).
/// A loop's tuple may be carried into the next iteration and is left as it was.
/// </summary>
public sealed partial class Lowering
{
    private static bool ArenaTupleKeptReferenceEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLEKEPTREFERENCE") is null;

    private void HandArenaTupleReferenceToOwnedSlot(int elementTemp, TypeRef type, bool keepsReference)
    {
        if (!ArenaTupleKeptReferenceEnabled
            || _tcoCtx is not null
            || _generalRcBackEdgeLoop is not null
            || !RequestsClosureHolderResult(type)
            || (!keepsReference && EmitDeepCopyIsComplete(type)))
        {
            return;
        }

        int ownedSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        string arenaLabel = NewLabel("arena_tuple_element_not_counted");
        EmitSkipUnlessReferenceCounted(elementTemp, arenaLabel);
        Emit(new IrInst.StoreLocal(ownedSlot, elementTemp));
        Emit(new IrInst.Label(arenaLabel));
        RegisterGeneralRcOwnedSlot(ownedSlot, type);
    }
}
