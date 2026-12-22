using Ashes.Frontend;

namespace Ashes.Semantics;

// A match over a counted value whose every arm is a closure literal, or an `if` choosing between
// closure literals, builds counted closures: each holds a reference of its own to the parts it
// captured (CountedClosurePartCaptureType) and to every other heap value it captures without an owner
// in the function (EscapingClosureCanOwnUnownedCaptures), so the match releases the value behind
// them. An arena closure could only hold an arena copy of a part, which cost the size of the rest of
// a list at every step of a loop matching one (GRC_NO_COUNTEDMATCHARMCLOSURES). In a loop's body only
// a match that is not the loop's exit: an exit's literal is built by the exit's own rules.
public sealed partial class Lowering
{
    private LoweredValueRequest WithCountedMatchArmClosures(Expr.Match match, int valueTemp, bool tailPosition, LoweredValueRequest request)
        => MayCountMatchArmClosures(match, valueTemp, tailPosition, request) && ArmsAreClosuresOverMatchedParts(match)
            ? request.AddRuntime(condition: true, LoweredValueRuntimeRepresentation.Closure)
            : request;

    private bool MayCountMatchArmClosures(Expr.Match match, int valueTemp, bool tailPosition, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDMATCHARMCLOSURES") is null
            && GeneralRcEnabled
            && MatchArmClosureCaptureCopyEnabled
            && AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && (_tcoCtx is null || !tailPosition)
            && _lambdaDepth > 0
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && MatchReadsCountedValue(match.Value, valueTemp);

    private bool MatchReadsCountedValue(Expr value, int valueTemp)
        => value is Expr.Var variable
            ? LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false, PerceusPatternOwner: false } owner
                && owner.FrameDepth == _lambdaDepth
            : IsRuntimeManagedResultTemp(valueTemp);

    private bool ArmsAreClosuresOverMatchedParts(Expr.Match match)
    {
        bool capturesPart = false;
        foreach (MatchCase matchCase in match.Cases)
        {
            HashSet<string> parts = new(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, parts);
            if (!IsClosureArmOverParts(matchCase.Body, parts, ref capturesPart))
            {
                return false;
            }
        }

        return capturesPart;
    }

    private bool IsClosureArmOverParts(Expr body, HashSet<string> parts, ref bool capturesPart)
    {
        if (body is Expr.If conditional)
        {
            return IsClosureArmOverParts(conditional.Then, parts, ref capturesPart)
                && IsClosureArmOverParts(conditional.Else, parts, ref capturesPart);
        }

        if (body is not Expr.Lambda lambda)
        {
            return false;
        }

        HashSet<string> others = FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName });
        int captures = others.Count;
        others.ExceptWith(parts);
        capturesPart |= others.Count < captures;
        // A value the function owns would have to be moved into one arm's closure and released in the
        // others.
        return others.All(name => LookupOwnedValue(name) is null || IsScalarOrKnownFunction(name))
            && EscapingClosureCanOwnUnownedCaptures(lambda, others.Where(name => !IsScalarOrKnownFunction(name)).ToList());
    }

    private bool IsScalarOrKnownFunction(string name)
        => Lookup(name) is { } binding
            && (TryResolveKnownFunctionLabel(name, out _)
                || (!ContainsUnresolvedLayoutType(Prune(binding.Type), []) && CanArenaReset(Prune(binding.Type))));
}
