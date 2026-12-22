using Ashes.Frontend;

namespace Ashes.Semantics;

// A match over a counted value whose every arm is a closure literal builds counted closures: each
// holds a reference of its own to the parts it captured (CountedClosurePartCaptureType), so the
// match releases the value behind them. An arena closure could only hold an arena copy of a part,
// which cost the size of the rest of a list at every step of a loop matching one
// (GRC_NO_COUNTEDMATCHARMCLOSURES).
public sealed partial class Lowering
{
    private LoweredValueRequest WithCountedMatchArmClosures(Expr.Match match, int valueTemp, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDMATCHARMCLOSURES") is null
            && GeneralRcEnabled
            && MatchArmClosureCaptureCopyEnabled
            && AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && _tcoCtx is null
            && _lambdaDepth > 0
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && MatchReadsCountedValue(match.Value, valueTemp)
            && ArmsAreClosuresOverMatchedParts(match)
                ? request.AddRuntime(condition: true, LoweredValueRuntimeRepresentation.Closure)
                : request;

    private bool MatchReadsCountedValue(Expr value, int valueTemp)
        => value is Expr.Var variable
            ? LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false } owner
                && owner.FrameDepth == _lambdaDepth
            : IsRuntimeManagedResultTemp(valueTemp);

    // Beside the parts, an arm's closure may capture only scalars and known functions: any other
    // value has no reference the counted closure could take.
    private bool ArmsAreClosuresOverMatchedParts(Expr.Match match)
    {
        bool capturesPart = false;
        foreach (MatchCase matchCase in match.Cases)
        {
            if (matchCase.Body is not Expr.Lambda lambda)
            {
                return false;
            }

            HashSet<string> parts = new(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, parts);
            foreach (string name in FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName }))
            {
                if (parts.Contains(name))
                {
                    capturesPart = true;
                }
                else if (!IsScalarOrKnownFunction(name))
                {
                    return false;
                }
            }
        }

        return capturesPart;
    }

    private bool IsScalarOrKnownFunction(string name)
        => Lookup(name) is { } binding
            && (TryResolveKnownFunctionLabel(name, out _)
                || (!ContainsUnresolvedLayoutType(Prune(binding.Type), []) && CanArenaReset(Prune(binding.Type))));
}
