namespace Ashes.Semantics;

// `match first with | Pack(ys, f) -> if c then first else Pack([])(given (u) -> joinAll("")(ys))`: the
// function returns one of two arena constructors, and both may read the list `ys`, which an owned
// slot of the function keeps. The list is copied and released where the slot alone owns it and the
// result is the very constructor it was stored in (Lowering.ReturnedConstructorFieldCopy.cs). Where
// another constructor is returned, or one text sits twice in the result (`Box(s)(s :: rest)`), the
// slot was left to nobody. A user type with a declined closure beside counted fields already hands
// the closures its arena value borrows to the caller that asks; it hands on a kept text or list the
// same way. A counted result owns what it holds, and nothing is handed over behind one
// (EmitSkipHandOverBehindCountedMixedResult). A value that is or holds such a user type is not
// taken: its slot may hold the result a callee answered with (`own n = viaCapture(n)`), an arena
// cell whose text the slot owns, which the rule for whole results settles
// (GRC_NO_VALUEBEHINDMIXEDHOLDER).
public sealed partial class Lowering
{
    private bool IsValueBehindMixedHolder(GeneralRcOwnedSlot owned, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_VALUEBEHINDMIXEDHOLDER") is null
            && Prune(resultType) is TypeRef.TNamedType
            && IsMixedHolderResult(resultType)
            && owned.Loop is null
            && !HoldsMixedHolder(owned.Type, 0)
            && IsPlainOwnedValueSlot(owned)
            && IsPlainSlotBehindArenaResult(owned);

    // A value a scope kept alive because its result names it sits in a slot marked with that result
    // (Lowering.ViewedOwnerInOwnedSlot.cs). At the return the mark has done its work, and the slot is
    // offered like any other.
    private List<GeneralRcOwnedSlot> OfferViewedValuesBehindMixedHolder(List<GeneralRcOwnedSlot> kept, TypeRef resultType)
        => [.. kept.Select(owned => owned.AliasTemp >= 0 && IsValueBehindMixedHolder(owned with { AliasTemp = -1 }, resultType)
            ? owned with { AliasTemp = -1 }
            : owned)];

    // On a path that released its values already (`| 0 -> Name(..)` beside arms that use `names`)
    // every slot is empty. The bag of several would still be a cell of its own, which a forwarder
    // whose caller asked another function cannot hand on: none is made, and the caller finds its
    // request as it wrote it. A bag with places filled in later is made whole
    // (GRC_NO_EMPTYBAGSKIPPED).
    private void EmitSkipUnlessAnyOwner(int[] valueTemps, int bagSlot, string skipLabel)
    {
        if (bagSlot >= 0 || Environment.GetEnvironmentVariable("GRC_NO_EMPTYBAGSKIPPED") is not null)
        {
            return;
        }

        int anyTemp = valueTemps[0];
        foreach (int valueTemp in valueTemps.Skip(1))
        {
            int joinedTemp = NewTemp();
            Emit(new IrInst.OrInt(joinedTemp, anyTemp, valueTemp));
            anyTemp = joinedTemp;
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, anyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
    }

    // `if c then doubled(n) else other(n)`: a callee hands its owners over and then answers with a
    // counted copy of its result, or the function's own join made one. A counted value owns what it
    // holds, so the owners a call handed over have nothing left to keep. They are not handed on
    // behind such a value and are released (GRC_NO_BAGBEHINDCOUNTEDMIXEDRESULT). A slot that is not
    // a received bag may hold the returned value itself and is left to the rules for it.
    private void ReleaseReceivedBagsBehindCountedMixedResult(List<GeneralRcOwnedSlot> lists)
    {
        List<GeneralRcOwnedSlot> bags = [.. lists.Where(IsReceivedKeptOwnerBag)];
        if (bags.Count == 0
            || _keptOwnerHandOverResultTemp < 0
            || Environment.GetEnvironmentVariable("GRC_NO_BAGBEHINDCOUNTEDMIXEDRESULT") is not null)
        {
            return;
        }

        string arenaLabel = NewLabel("bags_behind_arena_result");
        EmitSkipUnlessReferenceCounted(_keptOwnerHandOverResultTemp, arenaLabel);
        EmitGeneralRcOwnedSlotDrops(bags);
        Emit(new IrInst.Label(arenaLabel));
    }
}
