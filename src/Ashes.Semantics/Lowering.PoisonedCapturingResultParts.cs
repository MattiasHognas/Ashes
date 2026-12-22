using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A fresh argument handed to a callee whose result reach is poisoned but whose account proves the
/// result never holds the argument itself (`mapg(mk)(range(3)([]))`, where `mapg` conses `f(h)`
/// onto its recursion) is released after the call as one the result cannot reach: the account lists
/// no part of the argument, because the unknown call `f(h)` it could not model left no entry. The
/// part is there all the same when the result may hold a function value: `mk(h)` is a closure whose
/// arena environment borrows `h`, so releasing the argument with its parts freed the string every
/// closure in the result still read. Such an argument is released spine-only, the release a result
/// that may reach the argument's parts gets, unless the result's type can hold none of them
/// (GRC_NO_POISONEDCAPTURINGRESULTPARTS).
/// </summary>
public sealed partial class Lowering
{
    private bool PoisonedCalleeResultMayCaptureArgumentPart(Expr rootExpr)
        => Environment.GetEnvironmentVariable("GRC_NO_POISONEDCAPTURINGRESULTPARTS") is null
            && GetOwnershipSummaryForCallRoot(rootExpr) is { ResultPoisoned: true }
            && _appliedCallFinalResultType is { } finalResultType
            && CallResultMayContainArgumentType(finalResultType, new TypeRef.TNever(), new HashSet<string>(StringComparer.Ordinal));
}
