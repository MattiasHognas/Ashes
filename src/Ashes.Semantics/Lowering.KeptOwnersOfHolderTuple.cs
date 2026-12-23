namespace Ashes.Semantics;

/// <summary>
/// A tuple holding a constructor cell with a function field outside the contract's types
/// (`store f = (f(0), 1)` with `f` returning `Action(Int -> Int)`, `(Wrap(..)(t), Wrap(None)(t))`) is
/// returned as an arena value, as a value of a non-regular type is: no part of it can be handed over,
/// and the owned values its cells borrow were kept by the function that made them. A caller asks for
/// those owners in the same way and keeps them behind the call's result
/// (GRC_NO_HOLDERTUPLEKEPTOWNERS).
/// </summary>
public sealed partial class Lowering
{
    private static bool HolderTupleKeptOwnersEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HOLDERTUPLEKEPTOWNERS") is null;

    // Whether a result of the type is an arena value whose kept owners go to a caller that asks.
    private bool ResultHandsKeptOwnersOver(TypeRef resultType)
        => ReachesNonRegularType(resultType)
            || BorrowsOwnersAsHolderList(resultType)
            || BorrowsOwnersBehindDeclinedClosure(resultType)
            || (HolderTupleKeptOwnersEnabled
                && (Prune(resultType) is TypeRef.TList list ? Prune(list.Element) : Prune(resultType)) is TypeRef.TTuple tuple
                && !ContainsUnresolvedLayoutType(tuple, [])
                && tuple.Elements.Any(RequestsClosureHolderResult));

    // The type of an owned slot such a caller can release: a contract type, a closure holder, whose
    // release by type reaches every part of it, or a tuple of such values.
    private bool IsKeptOwnerType(TypeRef type)
        => IsGeneralRcValueType(type)
            || (HolderTupleKeptOwnersEnabled
                && (RequestsClosureHolderResult(type)
                    || (Prune(type) is TypeRef.TTuple tuple && tuple.Elements.All(IsKeptOwnerPartType))));

    private bool IsKeptOwnerPartType(TypeRef type)
        => CanArenaReset(Prune(type))
            || Prune(type) is TypeRef.TStr
            || (Prune(type) is TypeRef.TList list && IsKeptOwnerPartType(list.Element))
            || IsKeptOwnerType(type);

    // Handing owners on with a returned closure passes that closure through a request cell, a use
    // the closure data gate cannot tell from storing it. The lowering that only collects the gate's
    // facts admits no function type, so every closure cell is outside the contract's types there,
    // and doing it for them would decline types the gate admits otherwise.
    private bool HandsOwnerOnWithClosure(GeneralRcOwnedSlot owned)
        => !owned.BehindHolderTuple || _closureLabelFacts is not null;
}
