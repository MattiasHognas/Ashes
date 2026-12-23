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
        MarkOuterOwnersReadThroughLetsOfArm(owners);
    }

    // `let w = ls(i) in match w with | s :: _ -> (let a = Some(s) in a) | [] -> st`: the owner the
    // arm's cell reads is the matched `let` itself, which belongs to a scope around the match. The
    // arm's exit keeps nothing of it, and that scope's exit released the list under the cell it
    // answers. Such an owner is one its scope's result may view: the exit copies the result onto
    // the counted heap before the release, or keeps the owner behind a result it cannot copy
    // (GRC_NO_LETBOUNDARMRESULTOUTEROWNER). The part need not be a text: the tail of a list of
    // integers or an inner list is released with the owner as well, so the owner is also marked as
    // one whose part the result may hold, which the exit takes for a view whatever the result's type.
    private void MarkOuterOwnersReadThroughLetsOfArm(List<OwnershipInfo> owners)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDARMRESULTOUTEROWNER") is not null
            || !GeneralRcEnabled)
        {
            return;
        }

        foreach (OwnershipInfo owner in owners)
        {
            if (owner is { RuntimeManaged: true, PerceusPatternOwner: false, IsDropped: false }
                && owner.FrameDepth == _lambdaDepth
                && !_ownershipScopes.Peek().Values.Any(scoped => ReferenceEquals(scoped, owner)))
            {
                owner.ResultMayViewValue = true;
                owner.ResultMayHoldPart = true;
            }
        }
    }

    private bool ScopeResultMayHoldPartOfOwner()
        => _ownershipScopes.Count > 0
            && _ownershipScopes.Peek().Values.Any(info => info is { IsDropped: false, ResultMayHoldPart: true });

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
                    CollectOwnersOfResultPosition(matchCase.Body, WithBindersOfClosedMatch(match, matchCase, bound, throughLet), throughLet, owners);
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
            case Expr.Call when throughLet && ArgumentsLetBoundCallResultMayHold(expression) is { } held:
                foreach (Expr argument in held)
                {
                    CollectOwnersOfResultPosition(argument, bound, throughLet, owners);
                }

                return;
        }

        foreach (Expr part in PartsOfAggregate(expression))
        {
            CollectOwnersOfResultPosition(part, bound, throughLet, owners);
        }
    }

    // `let a = match x with | h :: _ -> [h] | [] -> [] in if c then a else st`: the value bound to `a`
    // is a match whose arm builds a cell over a pattern binding. That binding's scope is closed
    // too, and what it names is a part of the match's scrutinee: inside a `let` value, or under a
    // match on a name a `let` of the chain bound, an arm's pattern bindings are read as the
    // scrutinee, so the owner the scrutinee reads is kept (GRC_NO_LETBOUNDMATCHBINDERREACH).
    private static Dictionary<string, Expr> WithBindersOfClosedMatch(Expr.Match match, MatchCase matchCase, Dictionary<string, Expr> bound, bool throughLet)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDMATCHBINDERREACH") is not null
            || !(throughLet || (match.Value is Expr.Var scrutinee && bound.ContainsKey(scrutinee.Name))))
        {
            return bound;
        }

        HashSet<string> binders = new(StringComparer.Ordinal);
        CollectPatternBinders(matchCase.Pattern, binders);
        if (binders.Count == 0)
        {
            return bound;
        }

        Dictionary<string, Expr> extended = new(bound, StringComparer.Ordinal);
        foreach (string binder in binders)
        {
            extended[binder] = match.Value;
        }

        return extended;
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
