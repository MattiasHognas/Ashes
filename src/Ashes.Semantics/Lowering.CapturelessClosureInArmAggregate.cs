using Ashes.Frontend;

namespace Ashes.Semantics;

// An `if` or `match` whose arms build one aggregate, its closure over a let's owner in one arm and
// over nothing in another (`if v > 4 then (Action(given (x) -> x + size(names)), names) else
// (Action(given (x) -> x), names)`). The first arm's aggregate is counted, since its closure took the
// owner over; the other stayed in the arena with its closure, so the join owned its value on one arm
// only, the function promised its caller nothing, and the counted aggregate leaked with all it holds.
// The closure that owns nothing is built counted beside such a sibling, and its aggregate follows it,
// as a closure that is the arm itself is (Lowering.CapturelessClosureArm.cs)
// (GRC_NO_CAPTURELESSCLOSUREINARMAGGREGATE).
public sealed partial class Lowering
{
    private static bool CapturelessClosureInArmAggregateEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTURELESSCLOSUREINARMAGGREGATE") is null;

    // The closure literals built counted because the same place of a sibling arm holds a counted one.
    private readonly HashSet<Expr.Lambda> _countedArmAggregateLiterals = new(ReferenceEqualityComparer.Instance);

    private void NoteCapturelessClosuresBesideCounted(Expr branch, Expr sibling)
    {
        if (CapturelessClosureInArmAggregateEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && _tcoCtx is null
            && AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement)
        {
            PairArmClosures(branch, sibling, inAggregate: false, 0);
        }
    }

    // Each arm of a match against every other one.
    private void NoteCapturelessClosuresOfMatchArms(Expr.Match match)
    {
        foreach (MatchCase matchCase in match.Cases)
        {
            foreach (MatchCase other in match.Cases)
            {
                if (!ReferenceEquals(matchCase.Body, other.Body))
                {
                    NoteCapturelessClosuresBesideCounted(matchCase.Body, other.Body);
                }
            }
        }
    }

    private void PairArmClosures(Expr branch, Expr sibling, bool inAggregate, int depth)
    {
        if (depth > 16)
        {
            return;
        }

        switch (StripOrSelf(branch), StripOrSelf(sibling))
        {
            case (Expr.Lambda literal, Expr.Lambda counted) when inAggregate:
                if (FreeVars(literal.Body, new HashSet<string>(StringComparer.Ordinal) { literal.ParamName }).All(IsScalarOrKnownFunction)
                    && RetainableArmCaptures(counted) is { } captures)
                {
                    _countedArmAggregateLiterals.Add(literal);
                    _retainingArmClosures[counted] = captures;
                }

                break;
            case (Expr.TupleLit tuple, Expr.TupleLit other) when tuple.Elements.Count == other.Elements.Count:
                for (int index = 0; index < tuple.Elements.Count; index++)
                {
                    PairArmClosures(tuple.Elements[index], other.Elements[index], inAggregate: true, depth + 1);
                }

                break;
            case (Expr.Call call, Expr.Call other)
                when IsConstructorApplication(call, out List<Expr> fields)
                    && IsConstructorApplication(other, out List<Expr> otherFields)
                    && fields.Count == otherFields.Count
                    && SameConstructor(call, other):
                for (int index = 0; index < fields.Count; index++)
                {
                    PairArmClosures(fields[index], otherFields[index], inAggregate: true, depth + 1);
                }

                break;
        }
    }

    // The closures beside such a literal, with the owners they capture. Each takes a reference of its
    // own to its owners, which stay with their scope: taken over on one arm, an owner was released
    // on none of the others.
    private readonly Dictionary<Expr.Lambda, HashSet<string>> _retainingArmClosures = new(ReferenceEqualityComparer.Instance);

    // The counted owners the closure captures, when it is one that owns them and each can be retained.
    private HashSet<string>? RetainableArmCaptures(Expr.Lambda closure)
    {
        if (_retainingArmClosures.TryGetValue(closure, out HashSet<string>? noted))
        {
            return noted;
        }

        if (!ClosureOwnsEscapingCaptures(closure))
        {
            return null;
        }

        HashSet<string> owners = new(StringComparer.Ordinal);
        foreach (string name in FreeVars(closure.Body, new HashSet<string>(StringComparer.Ordinal) { closure.ParamName }))
        {
            if (IsScalarOrKnownFunction(name))
            {
                continue;
            }

            if (LookupOwnedValue(name) is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false, PerceusPatternOwner: false } owner
                || owner.FrameDepth != _lambdaDepth
                || SlotBindingOf(name) is not { } binding
                || !IsRetainableClosurePart(Prune(binding.Type)))
            {
                return null;
            }

            owners.Add(name);
        }

        return owners;
    }

    private (int, TypeRef) LowerRetainingArmClosure(Expr.Lambda lambda, LoweredValueRequest request)
    {
        HashSet<string>? outerRetained = _runTimeRetainedCaptures;
        _runTimeRetainedCaptures = _retainingArmClosures.GetValueOrDefault(lambda) ?? outerRetained;
        try
        {
            return LowerLambda(lambda, request: request);
        }
        finally
        {
            _runTimeRetainedCaptures = outerRetained;
        }
    }

    private static bool SameConstructor(Expr.Call left, Expr.Call right)
        => CollectCallArgs(left, []) is Expr.Var leftName
            && CollectCallArgs(right, []) is Expr.Var rightName
            && string.Equals(leftName.Name, rightName.Name, StringComparison.Ordinal);

    private bool IsCountedArmAggregateLiteral(Expr expression)
        => expression is Expr.Lambda lambda && _countedArmAggregateLiterals.Contains(lambda);
}
