using Ashes.Frontend;

namespace Ashes.Semantics;

// Values that meet in one join live in one place. An `if` or `match` whose arms are tuple literals
// (`if c then (same(k), 1) else (k, 2)`, `k` a let-bound counted closure of a declined type) built
// one arm's tuple in the arena, over the arena or unknown closure a call or a literal yields, and
// the other on the reference-counted heap, since it holds the counted `k`. The function's return
// copies an arena result and releases the owners behind the copy; the counted tuple was returned
// as it is, holding a reference no caller knew of. A tuple literal an arm ends in, behind the
// arm's `let`s and its own `if`s and `match`es, stays in the arena when a sibling arm ends in a
// tuple literal of the same shape whose closure, in a position where this one names a counted
// closure of a declined type, is an arena value, or in a call. The decision is made before the
// tuple's owners are chosen (GRC_NO_ARMTUPLEBESIDEARENATUPLE).
public sealed partial class Lowering
{
    // The element lists of the arm tuples kept in the arena.
    private readonly HashSet<IReadOnlyList<Expr>> _armTuplesBesideArenaTuples = new(ReferenceEqualityComparer.Instance);

    // The arm tuples an enclosing join has already decided for this lowering: the join they are a
    // direct arm of adds to that decision and does not withdraw it.
    private readonly HashSet<IReadOnlyList<Expr>> _armTuplesDecidedByEnclosingJoin = new(ReferenceEqualityComparer.Instance);

    // What an arm ends in, whether an `if` or `match` of the arm lies between, and the names the
    // arm binds on the way.
    private readonly record struct ArmTerminal(Expr Expression, bool Nested, string[] Bound);

    private void NoteArmTupleBesideArenaTuple(Expr branch, IEnumerable<Expr> siblings)
    {
        List<ArmTerminal> own = [];
        CollectArmTerminals(branch, false, [], own);
        List<ArmTerminal>? others = null;
        foreach (ArmTerminal terminal in own)
        {
            if (terminal.Expression is not Expr.TupleLit tuple || !WithdrawEarlierArmTupleNote(tuple, terminal.Nested))
            {
                continue;
            }

            if (others is null)
            {
                others = [];
                foreach (Expr sibling in siblings)
                {
                    CollectArmTerminals(sibling, false, [], others);
                }
            }

            if (others.Exists(other => IsArenaTerminalBeside(tuple, terminal.Bound, other)))
            {
                _armTuplesBesideArenaTuples.Add(tuple.Elements);
            }
        }
    }

    // A note left by an earlier lowering of the same literal (another specialization) does not
    // decide this one: the outermost join the literal ends an arm of withdraws it. False when the
    // rule is off.
    private bool WithdrawEarlierArmTupleNote(Expr.TupleLit tuple, bool nested)
    {
        if (nested)
        {
            _armTuplesDecidedByEnclosingJoin.Add(tuple.Elements);
            _armTuplesBesideArenaTuples.Remove(tuple.Elements);
        }
        else if (!_armTuplesDecidedByEnclosingJoin.Contains(tuple.Elements))
        {
            _armTuplesBesideArenaTuples.Remove(tuple.Elements);
        }

        return Environment.GetEnvironmentVariable("GRC_NO_ARMTUPLEBESIDEARENATUPLE") is null
            && GeneralRcEnabled
            && ArenaClosureTwinEnabled;
    }

    private bool IsArenaTerminalBeside(Expr.TupleLit tuple, string[] bound, ArmTerminal other)
        => other.Expression switch
        {
            Expr.TupleLit sibling => sibling.Elements.Count == tuple.Elements.Count
                && HoldsArenaClosureWhereCountedIsNamed(tuple, bound, sibling, other.Bound),
            Expr.Call => ArmTupleBesideCallEnabled && HoldsArenaClosureWhereCountedIsNamed(tuple, bound, null, other.Bound),
            _ => false,
        };

    // A sibling arm that is a call yields a tuple this lowering cannot place: it is an arena value
    // unless the callee hands it over, and then an owned slot holds it as it would without the join
    // (GRC_NO_ARMTUPLEBESIDECALL).
    private static bool ArmTupleBesideCallEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARMTUPLEBESIDECALL") is null;

    // An arm that ends in an `if` or a `match` ends in what their arms end in
    // (GRC_NO_ARMTUPLEBEHINDNESTEDARMS).
    private static bool ArmTupleBehindNestedArmsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARMTUPLEBEHINDNESTEDARMS") is null;

    private static void CollectArmTerminals(Expr expression, bool nested, List<string> bound, List<ArmTerminal> into)
    {
        int boundBefore = bound.Count;
        Expr result = expression;
        while (result is Expr.Let let)
        {
            bound.Add(let.Name);
            result = let.Body;
        }

        if (result is Expr.If conditional && ArmTupleBehindNestedArmsEnabled)
        {
            CollectArmTerminals(conditional.Then, true, bound, into);
            CollectArmTerminals(conditional.Else, true, bound, into);
        }
        else if (result is Expr.Match match && ArmTupleBehindNestedArmsEnabled)
        {
            foreach (MatchCase matchCase in match.Cases)
            {
                int boundByCase = bound.Count;
                HashSet<string> binders = new(StringComparer.Ordinal);
                CollectPatternBinders(matchCase.Pattern, binders);
                bound.AddRange(binders);
                CollectArmTerminals(matchCase.Body, true, bound, into);
                bound.RemoveRange(boundByCase, bound.Count - boundByCase);
            }
        }
        else
        {
            into.Add(new ArmTerminal(result, nested, bound.Count == 0 ? [] : bound.ToArray()));
        }

        bound.RemoveRange(boundBefore, bound.Count - boundBefore);
    }

    // The names are looked up where the join is, so an element naming what its own arm binds on the
    // way to the literal is not judged.
    private bool HoldsArenaClosureWhereCountedIsNamed(Expr.TupleLit tuple, string[] bound, Expr.TupleLit? sibling, string[] siblingBound)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            if (tuple.Elements[index] is Expr.Var variable
                && Array.IndexOf(bound, variable.Name) < 0
                && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsDropped: false, Type: { } type }
                && ResolveTypeDeep(type) is TypeRef.TFun function
                && !HasFreeTypeVariables(function)
                && !IsClosureTypeAdmitted(function)
                && (sibling is null
                    || ((sibling.Elements[index] is not Expr.Var other || Array.IndexOf(siblingBound, other.Name) < 0)
                        && SiblingIsArenaClosure(sibling.Elements[index]))))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsArmTupleBesideArenaTuple(IReadOnlyList<Expr>? sources)
        => sources is not null && _armTuplesBesideArenaTuples.Contains(sources);
}
