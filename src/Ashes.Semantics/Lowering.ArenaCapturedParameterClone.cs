using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena tuple the function returns stores an independent copy of the entry-normalized string
// parameter read as one of its elements, and the parameter is released behind the tuple when no
// other element mentions it (ReachesResultOnlyAsClonedTupleElement). An element that is a closure
// literal capturing the parameter (`(given (u: Str) -> name + u, name)`) declined that release,
// though an arena closure holds a complete arena copy of the string too
// (TryCopyNormalizedParameterArenaCapture): the owned parameter was referenced by nothing and
// stayed live, one string per call. Such a closure element, recorded as its capture is copied,
// qualifies like an element not mentioning the parameter (GRC_NO_ARENACAPTUREDPARAMCLONE).
public sealed partial class Lowering
{
    private readonly HashSet<Expr.Lambda> _parameterArenaCopiedLambdas = new(ReferenceEqualityComparer.Instance);

    // Forgets what an earlier lowering of the closure recorded: only this lowering's capture counts.
    private void ForgetParameterArenaCopy(Expr.Lambda lambda, string capture)
    {
        if (_normalizedAlwaysReturnedParameter is (string name, _, _) && string.Equals(capture, name, StringComparison.Ordinal))
        {
            _parameterArenaCopiedLambdas.Remove(lambda);
        }
    }

    private int NoteParameterArenaCopy(Expr.Lambda lambda, int storedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENACAPTUREDPARAMCLONE") is null
            && _normalizedAlwaysReturnedParameter is (_, _, TypeRef type)
            && Prune(type) is TypeRef.TStr)
        {
            _parameterArenaCopiedLambdas.Add(lambda);
        }

        return storedTemp;
    }

    private bool IsClosureElementHoldingParameterCopy(Expr element)
        => element is Expr.Lambda lambda && _parameterArenaCopiedLambdas.Contains(lambda);
}
