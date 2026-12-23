using Ashes.Frontend;

namespace Ashes.Semantics;

// A recursive function returning a closure over the closure its own call returned (`let prev =
// deep(n - 1) in given (u) -> .. prev(u) ..`). Whether the function's result is counted is only known
// once its body is lowered, so the self-call's result was taken as an arena value. When the result
// turned out counted, the closure returned over it took a reference of its own, and the one the
// self-call handed over was released by no one: a closure, with everything it holds, for every level.
// The self-call asks for the closure, as a call of a function the caller cannot name does, and the
// function answers once its result is known to be counted on every path (GRC_NO_CLOSURESELFCALLASKS).
public sealed partial class Lowering
{
    private static bool ClosureSelfCallAsksEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURESELFCALLASKS") is null;

    private int[]? UnsettledClosureSelfCallParts(Expr rootExpr, int argumentCount, TypeRef resultType)
        => IsUnsettledClosureSelfCall(rootExpr, argumentCount, resultType) ? UnknownCalleeClosureResultParts : null;

    private bool IsUnsettledClosureSelfCall(Expr rootExpr, int argumentCount, TypeRef resultType)
        => ClosureSelfCallAsksEnabled
            && UnknownCalleeClosureResultRequestEnabled
            && TupleResultPartsSignalEnabled
            && RequestsWholeClosureResult(resultType)
            && !ContainsUnresolvedLayoutType(Prune(resultType), [])
            && TryResolveKnownFunctionLabel(CallRoot(rootExpr), out string label)
            && _loweringFunctionLabels.Contains(label)
            && CalleeResultUnsettled(label, argumentCount);

    // The reads of a let's closure result retained or copied for the let (EmitAdmittedLetResultCopy).
    private readonly HashSet<IrInst> _ownedLetClosureReads = new(ReferenceEqualityComparer.Instance);

    private bool IsOwnedClosureCopyRead(IrInst definition)
        => ClosureSelfCallAsksEnabled && (_stageClosureResultCopies.Contains(definition) || _ownedLetClosureReads.Contains(definition));

    // A closure made on the counted heap that owns each of its captures, or captures nothing.
    private bool IsFreshOwningClosure(IrInst definition)
        => ClosureSelfCallAsksEnabled
            && definition is IrInst.MakeClosure { RuntimeManaged: true } make
            && (make.EnvSizeBytes == 0 || OwnsEveryCaptureOfFreshClosure(make.FuncLabel));
}
