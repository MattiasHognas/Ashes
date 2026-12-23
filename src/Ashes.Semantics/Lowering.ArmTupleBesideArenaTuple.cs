using Ashes.Frontend;

namespace Ashes.Semantics;

// Values that meet in one join live in one place. An `if` or `match` whose arms are tuple literals
// (`if c then (same(k), 1) else (k, 2)`, `k` a let-bound counted closure of a declined type) built
// one arm's tuple in the arena, over the arena or unknown closure a call or a literal yields, and
// the other on the reference-counted heap, since it holds the counted `k`. The function's return
// copies an arena result and releases the owners behind the copy; the counted tuple was returned
// as it is, holding a reference no caller knew of. A tuple literal that is an arm's own result
// stays in the arena when a sibling arm is a tuple literal of the same shape whose closure, in a
// position where this one names a counted closure of a declined type, is an arena value. The
// decision is made before the tuple's owners are chosen (GRC_NO_ARMTUPLEBESIDEARENATUPLE).
public sealed partial class Lowering
{
    // The element lists of the arm tuples kept in the arena.
    private readonly HashSet<IReadOnlyList<Expr>> _armTuplesBesideArenaTuples = new(ReferenceEqualityComparer.Instance);

    private void NoteArmTupleBesideArenaTuple(Expr branch, IEnumerable<Expr> siblings)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARMTUPLEBESIDEARENATUPLE") is not null
            || !GeneralRcEnabled
            || !ArenaClosureTwinEnabled
            || branch is not Expr.TupleLit tuple)
        {
            return;
        }

        foreach (Expr sibling in siblings)
        {
            if (sibling is Expr.TupleLit other && other.Elements.Count == tuple.Elements.Count && HoldsArenaClosureWhereCountedIsNamed(tuple, other))
            {
                _armTuplesBesideArenaTuples.Add(tuple.Elements);
                return;
            }
        }
    }

    private bool HoldsArenaClosureWhereCountedIsNamed(Expr.TupleLit tuple, Expr.TupleLit sibling)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            if (tuple.Elements[index] is Expr.Var variable
                && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsDropped: false, Type: { } type }
                && ResolveTypeDeep(type) is TypeRef.TFun function
                && !HasFreeTypeVariables(function)
                && !IsClosureTypeAdmitted(function)
                && SiblingIsArenaClosure(sibling.Elements[index]))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsArmTupleBesideArenaTuple(IReadOnlyList<Expr>? sources)
        => sources is not null && _armTuplesBesideArenaTuples.Contains(sources);
}
