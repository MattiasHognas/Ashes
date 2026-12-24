namespace Ashes.Semantics;

/// <summary>
/// The handed-over results of a type with a function field that a loop's back edge could not
/// release. Such a result is kept in an owned slot, and the back edge releases the earlier
/// iteration's only where no successor can still hold it. A loop that hands the result on as its
/// next parameter and shifts that parameter into another (<c>loop(own(i))(a)</c>), or builds its
/// next state around a part of it (<c>loop((own(i), a))</c>), holds the value for more than one
/// iteration: the back edge leaves it, and the next iteration's save overwrote the slot unreleased.
/// The parameters are arena values that own nothing, so the value has no owner to move with it. It
/// is moved onto a list beside the loop instead, one cell per iteration, released when the function
/// returns a value that does not reach the slot the results passed through
/// (<c>GRC_NO_CLOSUREHOLDERLOOPPREDECESSORKEEP</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ClosureHolderLoopPredecessorKeepEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDERLOOPPREDECESSORKEEP") is null;

    // Before the predecessor slot is stored again: the back edge clears the slot when it releases
    // the value, so a value still there is one it left to a successor.
    private void KeepUnreleasedPredecessorOfClosureHolderLoop(int predecessorSlot, int ownedSlot, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (!ClosureHolderLoopPredecessorKeepEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _tcoCtx is null
            || !(RequestsClosureHolderResult(pruned) || IsKeptClosureTuple(pruned)))
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, predecessorSlot));
        KeepOwnerBehindArenaValue(heldTemp, pruned, heldTemp);
        _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { KeptOf = ownedSlot, HandedOwnersOf = -1 };
    }
}
