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
            && (RequestsWholeClosureResult(resultType) || (HolderSelfCallAsksEnabled && RequestsClosureHolderResult(resultType)))
            && TryResolveKnownFunctionLabel(CallRoot(rootExpr), out string label)
            && (!ContainsUnresolvedLayoutType(Prune(resultType), []) || AsksForOpenClosureResult(label))
            && _loweringFunctionLabels.Contains(label)
            && !IsPartialSelfCall(label, argumentCount)
            && CalleeResultUnsettled(label, argumentCount);

    // The same for a value of a type holding a closure in a field (`let r = loop(i + 1)(n)(Fn(tx(i),
    // cl(tx(i)))) in r`): the function copies its result onto the counted heap, or retains a counted
    // one, and the reference its own call handed over stayed behind on every level
    // (GRC_NO_HOLDERSELFCALLASKS).
    private static bool HolderSelfCallAsksEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HOLDERSELFCALLASKS") is null;

    // The self-call of a constrained function (`let g = levels(n - 1) in given (x) -> g(x)` with an
    // `x + x` at the last level) has a result of an open type for good: the function is lowered once
    // for every type its evidence stands for. The closure is released by its header, whatever its
    // type, so the call asks for it as well: unasked, the counted copy the last level made of its
    // evidence stage's result was left to the level above, which took it as an arena value
    // (GRC_NO_OPENCLOSURESELFCALLASKS).
    private bool AsksForOpenClosureResult(string label)
        => OpenClosureSelfCallAsksEnabled && _ownEvidenceStageLabels.Contains(label);

    private static bool OpenClosureSelfCallAsksEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPENCLOSURESELFCALLASKS") is null;

    // The parameters each function takes, those of the lambdas its body is made of included.
    private readonly Dictionary<string, int> _curriedParameterCounts = new(StringComparer.Ordinal);

    // A self-call given fewer arguments than the function takes (the first application of
    // `lastly(rest)(Some(xs))`) returns the closure of the function's next stage, which the function
    // does not hand over: it has nothing to answer (GRC_NO_CLOSURESELFCALLFULLASKS).
    private bool IsPartialSelfCall(string label, int argumentCount)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURESELFCALLFULLASKS") is null
            && argumentCount < _curriedParameterCounts.GetValueOrDefault(label);

    // The read of a closure copied or retained for a scope's result (EmitStageClosureResultCopy,
    // EmitAdmittedLetResultCopy): a reference of the function's own.
    private bool IsOwnedClosureCopyRead(IrInst definition)
        => ClosureSelfCallAsksEnabled && (_stageClosureResultCopies.Contains(definition) || _admittedClosureResultCopies.Contains(definition));

    // A closure made on the counted heap that owns each of its captures, or captures nothing.
    private bool IsFreshOwningClosure(IrInst definition)
        => ClosureSelfCallAsksEnabled
            && definition is IrInst.MakeClosure { RuntimeManaged: true } make
            && (make.EnvSizeBytes == 0 || OwnsEveryCaptureOfFreshClosure(make.FuncLabel));
}
