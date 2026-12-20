using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A parameter left the caller's arena value because every escaping use of it is a field of an
    // aggregate that stays in the arena: a string kept only by closure-field records, or a list
    // whose heads are kept only by unresolved-layout tuples. Null for any other parameter.
    private TcoRcEligibility? ArenaKeptParameterEligibility(TcoContext tco, TcoParamStaticFacts facts, TypeRef parameterType)
    {
        if (parameterType is TypeRef.TStr && IsStringKeptOnlyByClosureRecords(tco, facts))
        {
            return new TcoRcEligibility(
                OwnershipShapeEligible: false,
                ResolvedLayoutEligible: true,
                TcoRuntimeManagedKind.Ordinary,
                TcoRcEligibilityReason.ClosureRecordString);
        }

        if (parameterType is TypeRef.TList && IsListKeptOnlyByArenaAggregates(tco, facts))
        {
            return new TcoRcEligibility(
                OwnershipShapeEligible: false,
                ResolvedLayoutEligible: true,
                TcoRuntimeManagedKind.List,
                TcoRcEligibilityReason.ArenaAggregateList);
        }

        if (FunctionHandlesNonRegularValue(tco))
        {
            return new TcoRcEligibility(
                OwnershipShapeEligible: false,
                ResolvedLayoutEligible: false,
                TcoRuntimeManagedKind.None,
                TcoRcEligibilityReason.NonRegularAggregate);
        }

        return null;
    }

    // A value of a non-regular type is built in the arena and releases nothing, so a parameter the
    // function may store into one (its result or another parameter is of such a type) stays the
    // caller's value: a counted copy made at entry would be stranded in the arena value.
    private bool FunctionHandlesNonRegularValue(TcoContext tco)
        => tco.ResultType is { } resultType && ReachesNonRegularType(resultType)
            || tco.ParamTypes.Values.Any(ReachesNonRegularType);

    // A list parameter the function only matches, whose heads escape only as elements of tuples
    // with an element of unresolved layout and whose tails go only to its own position at a
    // self-call (`(requirement, fallback) :: zip(rest)(fallback)` with `fallback` generic), stays
    // the caller's value. Such a tuple is built in the arena and releases nothing, so a
    // reference-counted copy of the list made at entry would leave every head the tuple retained
    // after the function released the copy (`GRC_NO_ARENAAGGREGATELIST`).
    private bool IsListKeptOnlyByArenaAggregates(TcoContext tco, TcoParamStaticFacts facts)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENAAGGREGATELIST") is not null
            || !GeneralRcEnabled
            || tco.Body is not { } body)
        {
            return false;
        }

        var walk = new ArenaAggregateListWalk(facts.ParamName, facts.ParameterOrdinal, tco.SelfName, tco.ParamNames.Count);
        return !ArenaAggregateListEscapes(body, walk) && walk.ArenaAggregateHeads > 0;
    }

    private sealed class ArenaAggregateListWalk(string name, int ordinal, string selfName, int parameterCount)
    {
        public string Name { get; } = name;
        public int Ordinal { get; } = ordinal;
        public string SelfName { get; } = selfName;
        public int ParameterCount { get; } = parameterCount;
        public HashSet<string> Heads { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Tails { get; } = new(StringComparer.Ordinal);
        public int ArenaAggregateHeads { get; set; }
        public HashSet<string> UnresolvedBinders { get; } = new(StringComparer.Ordinal);

        public bool Tracks(string read)
            => string.Equals(read, Name, StringComparison.Ordinal) || Heads.Contains(read) || Tails.Contains(read);
    }

    // True when the parameter, a head or a tail bound from it is read anywhere other than as the
    // scrutinee of a match, an element of an unresolved-layout tuple or the parameter's own
    // position at a self-call.
    private bool ArenaAggregateListEscapes(Expr expr, ArenaAggregateListWalk walk)
    {
        switch (expr)
        {
            case Expr.Var variable:
                return walk.Tracks(variable.Name);
            case Expr.Match { Value: Expr.Var { Name: var scrutinee } } match
                when string.Equals(scrutinee, walk.Name, StringComparison.Ordinal):
                return match.Cases.Any(matchCase => ArenaAggregateListCaseEscapes(matchCase, walk));
            case Expr.Match match:
                NoteUnresolvedElementBinders(match, walk);
                return ArenaAggregateListEscapes(match.Value, walk)
                    || match.Cases.Any(matchCase =>
                        (matchCase.Guard is { } guard && ArenaAggregateListEscapes(guard, walk))
                        || ArenaAggregateListEscapes(matchCase.Body, walk));
            case Expr.TupleLit tuple when tuple.Elements.Any(element => IsUnresolvedLayoutVariable(element, walk)):
                return tuple.Elements.Any(element => ArenaAggregateTupleElementEscapes(element, walk));
            case Expr.Call call when TryUnwindSelfCall(call, walk.SelfName, walk.ParameterCount, out List<Expr> arguments):
                return arguments.Where((argument, position) =>
                        !(position == walk.Ordinal && argument is Expr.Var { Name: var tail } && walk.Tails.Contains(tail))
                        && ArenaAggregateListEscapes(argument, walk))
                    .Any();
            case Expr.Call call:
                return ArenaAggregateListEscapes(call.Func, walk) || ArenaAggregateListEscapes(call.Arg, walk);
            case Expr.If conditional:
                return ArenaAggregateListEscapes(conditional.Cond, walk)
                    || ArenaAggregateListEscapes(conditional.Then, walk)
                    || ArenaAggregateListEscapes(conditional.Else, walk);
            case Expr.Let let:
                return ArenaAggregateListEscapes(let.Value, walk) || ArenaAggregateListEscapes(let.Body, walk);
            case Expr.Lambda lambda:
                return ArenaAggregateListEscapes(lambda.Body, walk);
            case Expr.Cons or Expr.TupleLit or Expr.ListLit or Expr.RecordLit or Expr.RecordUpdate:
                return EnumerateChildren(expr).Any(child => ArenaAggregateListEscapes(child, walk));
            default:
                return walk.Heads.Append(walk.Name).Concat(walk.Tails).Any(name => ExprReferencesName(expr, name));
        }
    }

    // A case of the match on the parameter: the empty list, or a cons binding a head and a tail
    // by name (or ignoring them). Any other pattern escapes.
    private bool ArenaAggregateListCaseEscapes(MatchCase matchCase, ArenaAggregateListWalk walk)
    {
        switch (matchCase.Pattern)
        {
            case Pattern.EmptyList or Pattern.Wildcard:
                break;
            case Pattern.Cons { Head: Pattern.Var or Pattern.Wildcard, Tail: Pattern.Var or Pattern.Wildcard } cons:
                if (cons.Head is Pattern.Var head)
                {
                    walk.Heads.Add(head.Name);
                }

                if (cons.Tail is Pattern.Var tail)
                {
                    walk.Tails.Add(tail.Name);
                }

                break;
            default:
                return true;
        }

        return (matchCase.Guard is { } guard && ArenaAggregateListEscapes(guard, walk))
            || ArenaAggregateListEscapes(matchCase.Body, walk);
    }

    private bool ArenaAggregateTupleElementEscapes(Expr element, ArenaAggregateListWalk walk)
    {
        if (element is Expr.Var { Name: var read } && walk.Heads.Contains(read))
        {
            walk.ArenaAggregateHeads++;
            return false;
        }

        return ArenaAggregateListEscapes(element, walk);
    }

    // A variable whose type has no resolved layout makes the tuple holding it an arena value: a
    // binding in scope of such a type, or a head matched out of a list whose element has one.
    private bool IsUnresolvedLayoutVariable(Expr element, ArenaAggregateListWalk walk)
        => element is Expr.Var { Name: var name }
            && (walk.UnresolvedBinders.Contains(name) || IsUnresolvedLayoutBinding(name));

    private bool IsUnresolvedLayoutBinding(string name)
        => Lookup(name) is Binding.Local local && ContainsUnresolvedLayoutType(Prune(local.T), []);

    // The cons-pattern heads of a match on a list in scope whose element layout is unresolved.
    private void NoteUnresolvedElementBinders(Expr.Match match, ArenaAggregateListWalk walk)
    {
        if (match.Value is not Expr.Var { Name: var scrutinee }
            || Lookup(scrutinee) is not Binding.Local { T: var scrutineeType }
            || Prune(scrutineeType) is not TypeRef.TList list
            || !ContainsUnresolvedLayoutType(Prune(list.Element), []))
        {
            return;
        }

        foreach (MatchCase matchCase in match.Cases)
        {
            if (matchCase.Pattern is Pattern.Cons { Head: Pattern.Var head })
            {
                walk.UnresolvedBinders.Add(head.Name);
            }
        }
    }
}
