using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool OwnedResultDerivedPartsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDRESULTDERIVEDPARTS") is null;

    // The call being finished, and the loop body calls whose result became an owned call-result slot
    // of the loop (TakeGeneralRcCallResultSlot): each such result is counted, a reference of its own
    // to everything it keeps, or a deep copy of an arena result.
    private Expr.Call? _finishingCall;
    private readonly Dictionary<TcoContext, HashSet<Expr.Call>> _loopOwnedSlotCalls = [];

    private T WithFinishingCall<T>(Expr.Call call, Func<T> finish)
    {
        Expr.Call? outer = _finishingCall;
        _finishingCall = call;
        try
        {
            return finish();
        }
        finally
        {
            _finishingCall = outer;
        }
    }

    private void NoteLoopOwnedSlotCall()
    {
        if (OwnedResultDerivedPartsEnabled && _finishingCall is { } call && (_tcoCtx ?? _generalRcBackEdgeLoop) is { } loop)
        {
            if (!_loopOwnedSlotCalls.TryGetValue(loop, out HashSet<Expr.Call>? calls))
            {
                calls = new HashSet<Expr.Call>(ReferenceEqualityComparer.Instance);
                _loopOwnedSlotCalls[loop] = calls;
            }

            calls.Add(call);
            _finishingCall = null;
        }
    }

    // Per successor, whether it names no loop parameter's part bare, where a name bound out of one of
    // the loop's owned call results, or derived from such names and owned call results alone, is a
    // part of that result and not of a parameter (`match pin(formal)(substitution) with | Some(next) ->
    // let pinned = match row with | None -> Some(next) | Some(r) -> pin(r)(next) in match pinned with
    // | Some(withRow) -> loop(rest)(withRow)`). Such a successor holds nothing of an earlier
    // iteration's value without a reference of its own (SuccessorsHoldNoParameterPartBare, taken per
    // successor): the binders in scope at a back edge were bound by this iteration's run of the
    // call, out of the value now in the slot, not out of the value it moved to the predecessor slot.
    private bool[] SuccessorsNamingNoOwnedResultFreeParameterPart(PendingTcoReset info, bool successorsNormalized)
    {
        if (!OwnedResultDerivedPartsEnabled
            || !OwnedResultSuccessorPartsEnabled
            || info.Tco.Body is not { } body
            || !_generalRcBackEdgeSlots.TryGetValue(_generalRcBackEdgeId, out List<GeneralRcOwnedSlot>? loopSlots))
        {
            return [];
        }

        HashSet<string> ownedBinders = new(StringComparer.Ordinal);
        foreach (GeneralRcOwnedSlot owned in loopSlots)
        {
            if (!owned.Predecessor && owned.Binders is { } binders)
            {
                ownedBinders.UnionWith(binders);
            }
        }

        List<string> parameters = info.Tco.ParamNames;
        HashSet<string> parameterParts = CollectDerivedNames(body, parameters, parameters, info.Tco.FlowPolicy);
        parameterParts.ExceptWith(ownedBinders);
        HashSet<Expr.Call> ownedCalls = _loopOwnedSlotCalls.GetValueOrDefault(info.Tco) ?? new HashSet<Expr.Call>(ReferenceEqualityComparer.Instance);
        parameterParts.IntersectWith(BareDerivedParameterParts(body, parameters, info.Tco.FlowPolicy, ownedBinders, ownedCalls));
        parameterParts.UnionWith(OwnedBindersHoldingParameterPart(info, body, ownedBinders));
        bool[] bare = new bool[info.ArgExpressions.Length];
        for (int index = 0; index < bare.Length; index++)
        {
            bare[index] = CanArenaReset(Prune(info.ArgTypes[index]))
                || SuccessorNormalizedOntoCountedHeap(info, index, successorsNormalized)
                || !NamesPartBare(info.ArgExpressions[index], parameterParts, 0);
        }

        return bare;
    }

    // The names that may hold a loop parameter's part bare: bound from a value naming one bare, to a
    // fixed point, without following an owned call result into the names derived from it, nor the
    // binders of `excluded`, the loop's own owned call results.
    private HashSet<string> BareDerivedParameterParts(Expr body, List<string> parameters, FlowCallPolicy policy, HashSet<string> excluded, HashSet<Expr.Call> ownedCalls)
    {
        HashSet<string> names = new(parameters, StringComparer.Ordinal);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (Expr? node in EnumerateFlowNodes(body))
            {
                changed |= node switch
                {
                    Expr.Match match when HoldsPartBare(match.Value, names, ownedCalls, 0) => AddArmBinders(match, names, excluded),
                    Expr.Let let when HoldsPartBare(let.Value, names, ownedCalls, 0) => !excluded.Contains(let.Name) && names.Add(let.Name),
                    Expr.LetResult letResult when HoldsPartBare(letResult.Value, names, ownedCalls, 0) => !excluded.Contains(letResult.Name) && names.Add(letResult.Name),
                    Expr.LetRecursive letRecursive when HoldsPartBare(letRecursive.Value, names, ownedCalls, 0) => names.Add(letRecursive.Name),
                    Expr.Call call => AddLambdaApplicationBinders(call, names, parameters, policy),
                    _ => false,
                };
            }
        }

        return names;
    }

    private static bool AddArmBinders(Expr.Match match, HashSet<string> names, HashSet<string> excluded)
    {
        bool changed = false;
        foreach (MatchCase matchCase in match.Cases)
        {
            HashSet<string> binders = new(StringComparer.Ordinal);
            CollectFlowPatternBinders(matchCase.Pattern, binders);
            binders.ExceptWith(excluded);
            foreach (string binder in binders)
            {
                changed |= names.Add(binder);
            }
        }

        return changed;
    }

    // Whether a value may hold one of the names' values bare: a match or a conditional is one of its
    // arms, an arm naming a binder of a scrutinee that holds such a value; anything else as
    // NamesPartBare sees it.
    private bool HoldsPartBare(Expr expression, HashSet<string> names, HashSet<Expr.Call> ownedCalls, int depth)
    {
        if (depth > 256)
        {
            return true;
        }

        switch (expression)
        {
            case Expr.Call call when ownedCalls.Contains(call):
                return false;
            case Expr.If conditional:
                return HoldsPartBare(conditional.Then, names, ownedCalls, depth + 1) || HoldsPartBare(conditional.Else, names, ownedCalls, depth + 1);
            case Expr.Match match:
                bool scrutineeHolds = HoldsPartBare(match.Value, names, ownedCalls, depth + 1);
                foreach (MatchCase matchCase in match.Cases)
                {
                    HashSet<string> armNames = names;
                    if (scrutineeHolds)
                    {
                        armNames = new HashSet<string>(names, StringComparer.Ordinal);
                        CollectFlowPatternBinders(matchCase.Pattern, armNames);
                    }

                    if (HoldsPartBare(matchCase.Body, armNames, ownedCalls, depth + 1))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return NamesPartBare(expression, names, depth);
        }
    }
}
