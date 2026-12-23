using Ashes.Frontend;

namespace Ashes.Semantics;

// Values that meet in one join live in one place. An `if` or `match` whose arms are tuple literals
// (`if c then (same(k), 1) else (k, 2)`, `k` a let-bound counted closure of a declined type) built
// one arm's tuple in the arena, over the arena or unknown closure a call or a literal yields, and
// the other on the reference-counted heap, since it holds the counted `k`. The function's return
// copies an arena result and releases the owners behind the copy; the counted tuple was returned
// as it is, holding a reference no caller knew of. A tuple literal that is an arm's own result,
// directly or at the end of the arm's `let`s, stays in the arena when a sibling arm ends in a tuple
// literal of the same shape whose closure, in a position where this one names a counted closure of
// a declined type, is an arena value, or in a call. The decision is made before the tuple's owners
// are chosen (GRC_NO_ARMTUPLEBESIDEARENATUPLE).
public sealed partial class Lowering
{
    // The element lists of the arm tuples kept in the arena.
    private readonly HashSet<IReadOnlyList<Expr>> _armTuplesBesideArenaTuples = new(ReferenceEqualityComparer.Instance);

    private void NoteArmTupleBesideArenaTuple(Expr branch, IEnumerable<Expr> siblings)
    {
        if (TerminalOfLets(branch) is not Expr.TupleLit tuple)
        {
            return;
        }

        // A note left by an earlier lowering of the same literal (another specialization) does not
        // decide this one.
        _armTuplesBesideArenaTuples.Remove(tuple.Elements);
        if (Environment.GetEnvironmentVariable("GRC_NO_ARMTUPLEBESIDEARENATUPLE") is not null
            || !GeneralRcEnabled
            || !ArenaClosureTwinEnabled)
        {
            return;
        }

        foreach (Expr sibling in siblings)
        {
            bool besideArena = TerminalOfLets(sibling) switch
            {
                Expr.TupleLit other => other.Elements.Count == tuple.Elements.Count && HoldsArenaClosureWhereCountedIsNamed(tuple, other),
                Expr.Call => ArmTupleBesideCallEnabled && HoldsArenaClosureWhereCountedIsNamed(tuple, null),
                _ => false,
            };
            if (besideArena)
            {
                _armTuplesBesideArenaTuples.Add(tuple.Elements);
                return;
            }
        }
    }

    // A sibling arm that is a call yields a tuple this lowering cannot place: it is an arena value
    // unless the callee hands it over, and then an owned slot holds it as it would without the join
    // (GRC_NO_ARMTUPLEBESIDECALL).
    private static bool ArmTupleBesideCallEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARMTUPLEBESIDECALL") is null;

    private static Expr TerminalOfLets(Expr expression)
    {
        Expr result = expression;
        while (result is Expr.Let let)
        {
            result = let.Body;
        }

        return result;
    }

    private bool HoldsArenaClosureWhereCountedIsNamed(Expr.TupleLit tuple, Expr.TupleLit? sibling)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            if (tuple.Elements[index] is Expr.Var variable
                && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsDropped: false, Type: { } type }
                && ResolveTypeDeep(type) is TypeRef.TFun function
                && !HasFreeTypeVariables(function)
                && !IsClosureTypeAdmitted(function)
                && (sibling is null || SiblingIsArenaClosure(sibling.Elements[index])))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsArmTupleBesideArenaTuple(IReadOnlyList<Expr>? sources)
        => sources is not null && _armTuplesBesideArenaTuples.Contains(sources);
}
