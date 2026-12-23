namespace Ashes.Semantics;

// `match first with | Pack(ys, f) -> if c then first else Pack([])(given (u) -> joinAll("")(ys))`: the
// function returns one of two arena constructors, and both may read the list `ys`, which an owned
// slot of the function keeps. The list is copied and released where the slot alone owns it and the
// result is the very constructor it was stored in (Lowering.ReturnedConstructorFieldCopy.cs). Where
// another constructor is returned, or one text sits twice in the result (`Box(s)(s :: rest)`), the
// slot was left to nobody. A user type with a declined closure beside counted fields already hands
// the closures its arena value borrows to the caller that asks; it hands on a kept text or list the
// same way. A counted result owns what it holds, and nothing is handed over behind one
// (EmitSkipHandOverBehindCountedMixedResult) (GRC_NO_VALUEBEHINDMIXEDHOLDER).
public sealed partial class Lowering
{
    private bool IsValueBehindMixedHolder(GeneralRcOwnedSlot owned, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_VALUEBEHINDMIXEDHOLDER") is null
            && Prune(resultType) is TypeRef.TNamedType
            && IsMixedHolderResult(resultType)
            && owned.Loop is null
            && IsPlainOwnedValueSlot(owned)
            && IsPlainSlotBehindArenaResult(owned);

    // A value a scope kept alive because its result names it sits in a slot marked with that result
    // (Lowering.ViewedOwnerInOwnedSlot.cs). At the return the mark has done its work, and the slot is
    // offered like any other.
    private List<GeneralRcOwnedSlot> OfferViewedValuesBehindMixedHolder(List<GeneralRcOwnedSlot> kept, TypeRef resultType)
        => [.. kept.Select(owned => owned.AliasTemp >= 0 && IsValueBehindMixedHolder(owned with { AliasTemp = -1 }, resultType)
            ? owned with { AliasTemp = -1 }
            : owned)];
}
