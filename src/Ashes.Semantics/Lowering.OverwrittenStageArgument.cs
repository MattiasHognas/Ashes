namespace Ashes.Semantics;

// The argument a curry stage's closure keeps waits in an owned slot, and a loop moves the slot's
// earlier value to a predecessor slot the back edge releases where no successor can hold it. Where
// a successor can (`gather(n - 1)(Some(mk(t)) :: acc)`, the arena closures in the list borrowing
// every round's `t`; `latest(n - 1)(Some(two(t)(g(Unit))))`, the text `g(Unit)` returned), the
// predecessor stayed, and the round after stored the slot again over it: all but the last two
// rounds' values were left to nobody. What the predecessor slot still holds when it is stored again
// goes onto a list tied to the owned slot instead: released at the return unless the result reaches
// the slot, and handed to the caller that asks for the owners behind the result, as the last two
// are (GRC_NO_OVERWRITTENSTAGEARGUMENTKEPT).
public sealed partial class Lowering
{
    private void KeepOverwrittenStageArgument(int predecessorSlot, int ownedSlot, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (Environment.GetEnvironmentVariable("GRC_NO_OVERWRITTENSTAGEARGUMENTKEPT") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || pruned is TypeRef.TFun
            || CanArenaReset(pruned)
            || ContainsUnresolvedLayoutType(pruned, []))
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, predecessorSlot));
        KeepOwnerBehindArenaValue(heldTemp, pruned, heldTemp);
        _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { KeptOf = ownedSlot, HandedOwnersOf = -1 };
    }
}
