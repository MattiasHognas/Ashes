namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool NonRegularLoopPredecessorKeepEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NONREGULARLOOPPREDECESSORKEEP") is null;

    // The back edge of a loop releases an earlier iteration's owned value once no successor can
    // reach it, and clears its slot. In a loop that handles a value of a non-regular type the
    // successors are arena values that hold parts without references of their own (a list handed to
    // `pick(entries(2)([]))(state)` and returned in its arena tuple beside the state), so such a
    // value often stays, and the slot is about to be stored again. Whatever it still holds is moved
    // onto a list kept until the function returns, released there unless the result reaches the
    // owned slot the values passed through, in which case it is handed to the caller.
    private void KeepUnreleasedPredecessorOfNonRegularLoop(int predecessorSlot, int ownedSlot, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (!NonRegularLoopPredecessorKeepEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _tcoCtx is not { } tco
            || pruned is TypeRef.TFun
            || ContainsUnresolvedLayoutType(pruned, [])
            || ReachesNonRegularType(pruned)
            || !FunctionHandlesNonRegularValue(tco))
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, predecessorSlot));
        KeepOwnerBehindArenaValue(heldTemp, pruned, heldTemp);
        _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { KeptOf = ownedSlot, HandedOwnersOf = -1 };
    }
}
