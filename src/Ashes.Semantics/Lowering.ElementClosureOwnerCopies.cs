using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A closure stored into an escaping arena aggregate beside a capture that has no counted copy
/// (<c>go(i - 1)((given (u) -&gt; joinAll("")(xs)) :: acc)</c>, <c>joinAll</c> a local function with
/// a trait requirement). A closure whose every capture could be counted stores an arena copy of each
/// `let` owner it captured, which lives as long as the aggregate. This one was taken for none of those:
/// it read <c>xs</c> as the owner held it, and the owner was released at the end of its iteration
/// under the list of closures. What the other captures are is of no matter to an arena closure:
/// the owners it captured are copied the same way (<c>GRC_NO_ELEMENTCLOSUREOWNERCOPIES</c>).
/// </summary>
public sealed partial class Lowering
{
    private bool CapturesOwnersWithArenaCopies(Expr element)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ELEMENTCLOSUREOWNERCOPIES") is not null || !GeneralRcEnabled)
        {
            return false;
        }

        List<Expr.Lambda> lambdas = [];
        CollectTerminalLambdas(element, lambdas);
        bool captures = false;
        foreach (Expr.Lambda lambda in lambdas)
        {
            foreach (string name in FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName }))
            {
                if (LookupOwnedValue(name) is not { RuntimeManaged: true } owner)
                {
                    continue;
                }

                if (!HasArenaCopyForElementClosure(owner))
                {
                    return false;
                }

                captures = true;
            }
        }

        return captures;
    }

    private bool HasArenaCopyForElementClosure(OwnershipInfo owner)
        => owner is { IsResource: false, IsResourceBearing: false, IsDropped: false, PerceusPatternOwner: false, Type: { } type }
            && owner.FrameDepth == _lambdaDepth
            && !IsFunctionOwnership(owner)
            && CanNormalizeRuntimeManagedResultIntoArena(Prune(type))
            && EmitDeepCopyIsComplete(Prune(type));
}
