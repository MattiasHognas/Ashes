using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure parameter whose back edges hand on a closure that came back through a generic identity
// (`let next = same(mk(i))`, `same : a -> a`, so by parametricity the result is the argument: the
// counted closure a parked slot holds the reference to), or another closure parameter placed on
// the reference-counted heap for the same reason (`go2(i - 1)(next)(a)`), or a choice between such
// values and the parameter itself (`if odd then next else acc`): kept in an arena slot, the
// closure was referenced by no one once the parked slot let go of it, so the parked slot kept it,
// and every later one, for the whole loop. Placed on the reference-counted heap, each slot takes a
// reference of its own at the back edge, and the parked predecessor is released after the
// successors are normalized (GRC_NO_IDENTITYCLOSURELOOPPARAM).
public sealed partial class Lowering
{
    private static bool IdentityClosureLoopParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_IDENTITYCLOSURELOOPPARAM") is null;

    private const int IdentityClosureSource = -1;

    private const int MatchedClosureSource = -2;

    // Resolved at the tail call, while the body's names are in scope: per argument, the values it
    // may be (IdentityClosureSource for an identity call's result, else a parameter ordinal), or
    // null for any other argument.
    private int[]?[] IdentityClosureArgumentSources(TcoContext tco, List<Expr> collectedArgs)
    {
        int[]?[] sources = new int[]?[collectedArgs.Count];
        if (!IdentityClosureLoopParameterEnabled)
        {
            return sources;
        }

        for (int index = 0; index < collectedArgs.Count; index++)
        {
            List<int> found = [];
            sources[index] = CollectIdentityClosureSources(tco, collectedArgs[index], found) ? [.. found] : null;
        }

        return sources;
    }

    private bool CollectIdentityClosureSources(TcoContext tco, Expr argument, List<int> found)
    {
        switch (argument)
        {
            case Expr.If choice:
                return CollectIdentityClosureSources(tco, choice.Then, found)
                    && CollectIdentityClosureSources(tco, choice.Else, found);
            case Expr.Var variable when LocalSlotOf(variable.Name) is int slot:
                int parameter = tco.ParamSlots.IndexOf(slot);
                if (parameter >= 0 && parameter < tco.ParamNames.Count
                    && string.Equals(variable.Name, tco.ParamNames[parameter], StringComparison.Ordinal))
                {
                    found.Add(parameter);
                    return true;
                }

                if (parameter < 0 && _letBindingValues.TryGetValue(slot, out Expr? value) && IsGenericIdentityCallOfCall(value))
                {
                    found.Add(IdentityClosureSource);
                    return true;
                }

                if (parameter < 0 && IdentityClosureOfParameterEnabled
                    && _letBindingValues.TryGetValue(slot, out Expr? passed)
                    && passed is Expr.Call { Arg: Expr.Var { } passedValue }
                    && IsGenericIdentityCall(passed))
                {
                    return CollectIdentityClosureSources(tco, passedValue, found);
                }

                if (parameter < 0 && IsMatchedClosureOfAdmittedType(variable.Name))
                {
                    found.Add(MatchedClosureSource);
                    return true;
                }

                return false;
            default:
                return false;
        }
    }

    // A closure matched out of a list the loop walks (`f :: tail -> last(f)(tail)`): the successor
    // is retained for the parameter, which released neither its predecessor nor its last value. In a
    // counted slot the back edge takes the retained reference over, retains a counted closure that
    // has none, and copies an arena one, which owns its captures only when the type is admitted to
    // counted data. The name's own reference is already marked as released at the tail call; the
    // successor is a duplicate of it (GRC_NO_MATCHEDCLOSURELOOPPARAM).
    private bool IsMatchedClosureOfAdmittedType(string name)
        => GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_MATCHEDCLOSURELOOPPARAM") is null
            && LookupOwnedValue(name) is { PerceusPatternOwner: true, Type: { } type }
            && Prune(type) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && IsClosureDataAdmissible(function);

    // After the body is lowered: an argument made only of identity results, the position's own
    // parameter and other accepted closure parameters, with at least one value that is not the
    // position's own parameter. Parameters that hand their closures on to each other (`go(b)(a)`, or
    // `if odd then next else b` beside `a`) are accepted together: a parameter already being decided
    // counts as accepted (greatest fixpoint over `visiting`), since every one of them takes a reference
    // of its own at the back edge whichever of the others it is handed (GRC_NO_IDENTITYCLOSURECYCLE;
    // off, a cycle declines all of its members).
    private bool IsIdentityClosureLoopArgument(PendingTcoReset reset, int ordinal, HashSet<int> visiting)
    {
        if (ordinal >= reset.IdentityClosureSources.Length
            || reset.IdentityClosureSources[ordinal] is not { } sources
            || ExitMayHoldUnacceptedClosureParameter(reset.Tco))
        {
            return false;
        }

        bool sawOther = false;
        foreach (int source in sources)
        {
            if (source == ordinal)
            {
                continue;
            }

            if (source is not (IdentityClosureSource or MatchedClosureSource)
                && !IsCountedLiteralPositionHandedOn(reset.Tco, source)
                && (visiting.Contains(source) ? !IdentityClosureCycleEnabled : !IsClosureLoopPositionAccepted(reset.Tco, source, [.. visiting, source])))
            {
                return false;
            }

            sawOther = true;
        }

        return sawOther || IdentitySelfHandOver(reset, ordinal);
    }

    // A position handed the parameter of a position that is rebuilt as a counted closure literal
    // (`go(i - 1)(given (k) -> own(k) + t)(f)`, `f` being the literal's parameter): the literal's
    // slot owns the closure the parameter names, as an accepted position's does. The read of `f` is
    // not known to be counted while the body is lowered (IsEarlyPlacedClosureParameter), so the
    // position it goes to stayed in the arena beside the literal's counted one: no back edge reset
    // the arena, and a loop returning the parameter crashed
    // (GRC_NO_COUNTEDLITERALPOSITIONHANDEDON).
    private bool IsCountedLiteralPositionHandedOn(TcoContext tco, int ordinal)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDLITERALPOSITIONHANDEDON") is null
            && IsCountedClosureLiteralPosition(tco, ordinal);

    // A back edge handing a position its own parameter through an identity (`let o = same(a)` as
    // `a`'s successor) adds nothing to it: it is skipped when the position is decided, and its
    // successor is retained like any other identity successor.
    private static bool IdentitySelfHandOver(PendingTcoReset reset, int ordinal)
        => IdentityClosureOfParameterEnabled
            && ordinal < reset.IdentityClosureSources.Length
            && reset.IdentityClosureSources[ordinal] is { Length: > 0 } sources
            && sources.All(source => source == ordinal);

    private int? LocalSlotOf(string name)
        => Lookup(name) switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => null,
        };

    private static bool IdentityClosureCycleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_IDENTITYCLOSURECYCLE") is null;

    private static bool IdentityClosureExitHandOverEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_IDENTITYCLOSUREEXITHANDOVER") is null
            && Environment.GetEnvironmentVariable("GRC_NO_IDENTITYCLOSURERESET") is null;

    private bool _identityClosureExitCheckSuspended;

    // A loop exit that hands on a closure parameter as it is (`then a`, `if pick then a else b`)
    // returns that slot's own reference when the parameter is placed on the reference-counted heap
    // (the exit transfer), so it is safe as long as every closure parameter an exit hands on is
    // accepted for that placement itself: an arena one holds no reference, and the counted closure
    // it may be is released with its counted slot. An exit that builds something out of a closure
    // parameter (a pair, a closure capturing it) declines (GRC_NO_IDENTITYCLOSUREEXITHANDOVER).
    private bool ExitMayHoldUnacceptedClosureParameter(TcoContext tco)
    {
        if (!IdentityClosureExitHandOverEnabled)
        {
            return ExitMayHoldClosureParameter(tco);
        }

        if (AnyUnadmittedClosurePositionDeclined(tco))
        {
            return true;
        }

        if (_identityClosureExitCheckSuspended)
        {
            return false;
        }

        if (tco.Body is not { } body)
        {
            return true;
        }

        List<Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        List<int> closureParameters = [.. Enumerable.Range(0, tco.ParamNames.Count)
            .Where(index => !tco.ParamTypes.TryGetValue(index, out TypeRef? type) || Prune(type) is TypeRef.TFun or TypeRef.TVar)];
        HashSet<int> handedOn = [];
        foreach (Expr exit in exits)
        {
            foreach (int index in closureParameters)
            {
                string name = tco.ParamNames[index];
                if (exit is Expr.Var variable && string.Equals(variable.Name, name, StringComparison.Ordinal)
                    || IsOwnedTupleOfParametersHolding(tco, exit, name))
                {
                    handedOn.Add(index);
                }
                else if (FlowMentionsName(exit, name, tco.ParamNames, tco.FlowPolicy, 0))
                {
                    if (!ClosureLiteralExitSettlesItsCapture(tco, exit, index))
                    {
                        return true;
                    }

                    handedOn.Add(index);
                }
            }
        }

        _identityClosureExitCheckSuspended = true;
        try
        {
            return handedOn.Any(index => !IsClosureLoopPositionAccepted(tco, index, [index]) && !IsCountedClosureLiteralPosition(tco, index));
        }
        finally
        {
            _identityClosureExitCheckSuspended = false;
        }
    }

    // A closure literal an exit returns over a closure parameter (`given (k) -> best(k) + f(k)`)
    // holds its capture by itself once the exit has settled it (SettleLoopExitClosureCaptures), so
    // the parameter is released behind it. Only in a loop none of whose closures came back through
    // an identity: a parked slot may hold one of those as well.
    private bool ClosureLiteralExitSettlesItsCapture(TcoContext tco, Expr exit, int ordinal)
        => exit is Expr.Lambda
            && LoopExitClosureCaptureEnabled
            && IsAdmittedOrNoClosureParameter(tco, ordinal)
            && _pendingTcoResets.Values.Where(reset => ReferenceEquals(reset.Tco, tco)).All(reset =>
                reset.IdentityClosureSources.All(sources => sources?.Contains(IdentityClosureSource) != true))
            && _pendingTcoResets.Values.Any(reset => ReferenceEquals(reset.Tco, tco)
                && reset.IdentityClosureSources.Any(sources => sources?.Contains(MatchedClosureSource) == true));

    // A loop whose exit may hand on one of its closure parameters (`then a`): the result's hand-over
    // from such a slot beside a parked slot holding the same closure is not proven, so it declines.
    private bool ExitMayHoldClosureParameter(TcoContext tco)
    {
        if (tco.Body is not { } body)
        {
            return true;
        }

        List<Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        List<string> closureParameters = [.. tco.ParamNames
            .Where((_, index) => !tco.ParamTypes.TryGetValue(index, out TypeRef? type) || Prune(type) is TypeRef.TFun or TypeRef.TVar)];
        return exits.Any(exit => closureParameters.Any(name => FlowMentionsName(exit, name, tco.ParamNames, tco.FlowPolicy, 0)));
    }

    private static void CollectLoopExitLeaves(Expr expression, string selfName, List<Expr> exits, int depth)
    {
        switch (expression)
        {
            case Expr.If choice when depth < 256:
                CollectLoopExitLeaves(choice.Then, selfName, exits, depth + 1);
                CollectLoopExitLeaves(choice.Else, selfName, exits, depth + 1);
                break;
            case Expr.Let let when depth < 256:
                CollectLoopExitLeaves(let.Body, selfName, exits, depth + 1);
                break;
            case Expr.Match match when depth < 256:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectLoopExitLeaves(matchCase.Body, selfName, exits, depth + 1);
                }

                break;
            case Expr.Call call when IsSelfCall(call, selfName):
                break;
            default:
                exits.Add(expression);
                break;
        }
    }

    private static bool IsSelfCall(Expr.Call call, string selfName)
    {
        Expr head = call;
        while (head is Expr.Call inner)
        {
            head = inner.Func;
        }

        return head is Expr.Var { Name: var name } && string.Equals(name, selfName, StringComparison.Ordinal);
    }

    // `f(g(..))` with `f` a function of the scheme `forall a. a -> a`, unconstrained: its result is
    // its argument.
    private bool IsGenericIdentityCallOfCall(Expr value)
        => value is Expr.Call { Arg: Expr.Call } && IsGenericIdentityCall(value);

    private bool IsGenericIdentityCall(Expr value)
        => value is Expr.Call { Func: Expr.Var { Name: var name } }
            && Lookup(name) switch
            {
                Binding.Scheme scheme => IsIdentityScheme(scheme.S),
                Binding.EnvScheme scheme => IsIdentityScheme(scheme.S),
                _ => false,
            };

    // `let older = same(a)` with `a` a closure parameter: by parametricity the let is `a` itself, so
    // it counts as that parameter (GRC_NO_IDENTITYCLOSUREOFPARAMETER).
    private static bool IdentityClosureOfParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_IDENTITYCLOSUREOFPARAMETER") is null;

    private static bool IsIdentityScheme(TypeScheme scheme)
        => scheme.Constraints.Count == 0
            && scheme.Body is TypeRef.TFun { Arg: TypeRef.TVar argument, Ret: TypeRef.TVar result }
            && argument.Id == result.Id
            && scheme.Quantified.Any(variable => variable.Id == argument.Id);

    // An identity successor (the parked closure, or a closure parameter) that is already counted is
    // retained rather than copied: the parked slot and the predecessor are released right after the
    // successors are normalized, and a copy of a closure whose label has no environment normalizer
    // (one mapping its captured list, say) shares the original's captures without a reference of
    // its own, so the original's dropper freed what the copy still read.
    private bool IsIdentityClosureSuccessorReference(PendingTcoReset info, int index, TypeRef argType)
        => IdentityClosureLoopParameterEnabled
            && argType is TypeRef.TFun
            && !info.RuntimeManagedArgResults[index]
            && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc
            && IsIdentityClosureLoopArgument(info, index, [index]);

    // A loop whose only counted parameters are identity closure positions takes the counted reset
    // as any other: without it the back edge took the arena path, which neither retains the
    // successors nor releases the predecessors, while the exit still released the slots as counted
    // (GRC_NO_IDENTITYCLOSURERESET).
    private bool IdentityClosureSuccessorResets(PendingTcoReset info, int index, TypeRef argType)
        => Environment.GetEnvironmentVariable("GRC_NO_IDENTITYCLOSURERESET") is null
            && IsIdentityClosureSuccessorReference(info, index, argType);

    // At the back edge, once the successors are normalized: a function successor in a
    // reference-counted position holds a reference of its own, whatever closure it is.
    private static bool SuccessorHoldsOwnClosureReference(PendingTcoReset info, int index, bool successorsNormalized)
        => IdentityClosureLoopParameterEnabled
            && successorsNormalized
            && !info.PassThrough[index]
            && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc;
}
