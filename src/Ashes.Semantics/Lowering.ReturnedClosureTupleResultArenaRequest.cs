using Ashes.Frontend;

namespace Ashes.Semantics;

// A function applied to more arguments than it takes (`through(xs)(3)`) runs the closure it
// returned. The function's label is known, so the call did not ask for an arena result as a call of
// an unknown callee does, but nothing known of the function says whether that closure builds its
// result on the counted heap: a tuple it did build there was taken as an arena value and never
// released, nor was its string. Such a call asks too: a callee with a counted tuple copies it into
// the arena and releases its own, any other ignores the request. Through a name bound to the
// closure the label was unknown and the call asked already
// (GRC_NO_RETURNEDCLOSURETUPLERESULTARENAREQUEST).
public sealed partial class Lowering
{
    private bool AppliesReturnedClosureForTuple(Expr rootExpr, int argumentCount, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCLOSURETUPLERESULTARENAREQUEST") is null
            && UnknownCalleeTupleArenaEnabled
            && Prune(resultType) is TypeRef.TTuple
            && TryResolveKnownFunctionLabel(rootExpr, out string label)
            && GetOwnershipSummaryForLabel(label) is { } summary
            && argumentCount > summary.Parameters.Count
            && !IsDirectRuntimeManagedFunctionCall(rootExpr, argumentCount, resultType)
            && !AppliedLambdaResultRuntimeManaged(rootExpr, argumentCount, resultType);
}
