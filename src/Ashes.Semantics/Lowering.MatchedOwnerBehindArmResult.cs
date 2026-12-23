using Ashes.Frontend;

namespace Ashes.Semantics;

// `use(match make(n) with | (f, s) -> Held(f)(s))`: the arm's result is an arena cell over parts of
// the matched pair, which the arm's exit releases. Such a result is copied onto the counted heap
// first, with references of its own (NormalizeArmResultBorrowingArmOwner). A type that copy does not
// express (a constructor holding a closure, a recursive type holding one, a tuple of either) was
// handed on as it was, over parts already released. The matched value is kept in an owned slot of the
// function instead, tied to the arm's result: released behind the last read of that result, as a
// value a `let` scope's result names is (ParkViewedOwner). A branch inside the arm only notes the
// owner, which its sibling branches share; the exit of the arm that matched it keeps it
// (GRC_NO_MATCHEDOWNERBEHINDARMRESULT).
public sealed partial class Lowering
{
    private readonly HashSet<OwnershipInfo> _ownersReadByArmResult = new(ReferenceEqualityComparer.Instance);

    private static bool MatchedOwnerBehindArmResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_MATCHEDOWNERBEHINDARMRESULT") is null;

    // Notes the owners an uncopied result of an arm, or of a branch of one, was built over.
    private void NoteOwnersReadByArmResult(Expr result, TypeRef resultType, List<Dictionary<string, OwnershipInfo>> scopes)
    {
        if (!MatchedOwnerBehindArmResultEnabled
            || _inCoroutineBody
            || Prune(resultType) is TypeRef.TFun
            || CollectBorrowedRuntimeOwners(result) is not { } owners)
        {
            return;
        }

        _ownersReadByArmResult.UnionWith(owners.Where(owner =>
            scopes.Exists(scope => scope.Values.Any(scoped => ReferenceEquals(scoped, owner)))));
    }

    // At an arm's exit, before its scope releases the arm's owners. An owner the result was written
    // over but no longer points into (`| x :: rest -> (None, "b" :: rest)`: the cell over `rest` was
    // copied whole into the arena) is left to the arm's scope: parked for a result that does not read
    // it, a function answering that result as it is released it nowhere
    // (GRC_NO_ARMRESULTREACHESOWNER).
    private void KeepOwnersReadByArmResult(int resultTemp, TypeRef resultType)
    {
        if (_ownersReadByArmResult.Count == 0 || _ownershipScopes.Count == 0)
        {
            return;
        }

        HashSet<int>? reached = Environment.GetEnvironmentVariable("GRC_NO_ARMRESULTREACHESOWNER") is null
            ? LocalSlotsReachingTemps([resultTemp])
            : null;
        foreach (OwnershipInfo owner in _ownershipScopes.Peek().Values.Distinct().ToList())
        {
            if (_ownersReadByArmResult.Remove(owner) && !owner.IsDropped && reached?.Contains(owner.Slot) != false)
            {
                KeepMatchedFieldsWithTheirWrapper(owner);
                ParkViewedOwner(owner, resultTemp, resultType);
                owner.ReleaseKind = ResourceReleaseKind.Moved;
            }
        }
    }
}
