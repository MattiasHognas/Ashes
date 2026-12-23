using Ashes.Frontend;

namespace Ashes.Semantics;

// `use(match make(n) with | (f, s) -> let h = Held(f)(s) in h)`: the arm hands on a cell a `let`
// inside it named. The name's scope is closed when the arm's result is judged, so nothing told that
// the result is built over parts of the matched value, and the arm's exit released them. The arm's
// result positions (behind `let` bodies, `if` branches and nested arms) are walked at its exit; where
// one is or holds a name such a `let` bound, the value bound to it is read instead, and the owners
// that value reads are kept as those of a cell written in its place
// (GRC_NO_LETBOUNDARMRESULTOWNER).
public sealed partial class Lowering
{
    private static bool LetBoundArmResultOwnerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDARMRESULTOWNER") is null;

    private void NoteOwnersReadThroughLetsOfArm(Expr armBody, int resultTemp, TypeRef resultType)
    {
        if (!LetBoundArmResultOwnerEnabled
            || !MatchedOwnerBehindArmResultEnabled
            || _inCoroutineBody
            || _ownershipScopes.Count == 0
            || _ownershipScopes.Peek().Count == 0
            || IsRuntimeManagedResultTemp(resultTemp)
            || CanArenaReset(Prune(resultType))
            || Prune(resultType) is TypeRef.TFun)
        {
            return;
        }

        List<OwnershipInfo> owners = [];
        CollectOwnersOfResultPosition(armBody, new Dictionary<string, Expr>(StringComparer.Ordinal), false, owners);
        _ownersReadByArmResult.UnionWith(owners.Where(owner =>
            _ownershipScopes.Peek().Values.Any(scoped => ReferenceEquals(scoped, owner))));
    }

    // The values the enclosing `let`s bound are in `bound`; `throughLet` says the expression is itself
    // such a value, whose own reads count. A name is followed once on a path, so one bound again over
    // itself (`let h = wrap(h)`) ends.
    private void CollectOwnersOfResultPosition(Expr expression, Dictionary<string, Expr> bound, bool throughLet, List<OwnershipInfo> owners)
    {
        switch (expression)
        {
            case Expr.Let let:
                CollectOwnersOfResultPosition(let.Body, new Dictionary<string, Expr>(bound, StringComparer.Ordinal) { [let.Name] = let.Value }, throughLet, owners);
                return;
            case Expr.If conditional:
                CollectOwnersOfResultPosition(conditional.Then, bound, throughLet, owners);
                CollectOwnersOfResultPosition(conditional.Else, bound, throughLet, owners);
                return;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectOwnersOfResultPosition(matchCase.Body, bound, throughLet, owners);
                }

                return;
            case Expr.Var variable when bound.TryGetValue(variable.Name, out Expr? value):
                Dictionary<string, Expr> outer = new(bound, StringComparer.Ordinal);
                _ = outer.Remove(variable.Name);
                CollectOwnersOfResultPosition(value, outer, throughLet: true, owners);
                return;
            case Expr.Var or Expr.QualifiedVar when throughLet:
                owners.AddRange(CollectBorrowedRuntimeOwners(expression) ?? []);
                return;
        }

        foreach (Expr part in PartsOfAggregate(expression))
        {
            CollectOwnersOfResultPosition(part, bound, throughLet, owners);
        }
    }

    private IEnumerable<Expr> PartsOfAggregate(Expr expression)
        => expression switch
        {
            Expr.TupleLit tuple => tuple.Elements,
            Expr.RecordLit record => record.Fields.Select(field => field.Value),
            Expr.ListLit list => list.Elements,
            Expr.Cons cons => [cons.Head, cons.Tail],
            Expr.Call when TryDescribeConstructorExpression(expression, out _, out List<Expr>? arguments, out _) && arguments is not null => arguments,
            _ => [],
        };
}
