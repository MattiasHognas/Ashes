using Ashes.Frontend;

namespace Ashes.Semantics;

// A call applying more arguments than its function declares, whose result is the closure the last
// applied stage builds (`pair(xs)(2)` with `let pair xs = (... let mk k y = (let own = ... in
// given (x) -> ...) in mk(1))`), was lowered as bare closure calls: the result closure had no owner
// and, the result being a function, the stage it was applied through was not released either, so
// both closures and every owner they retained stayed live. When the chain of returned labels is
// known to the result, the stage before it returns a counted value and builds the result's label
// only counted, and that label retained or copied every capture (it shares nothing with the stage
// it came from), the result is a counted closure the caller owns and the stages before it are
// released as for a call whose result is no function (GRC_NO_OVERAPPLIEDSTAGECLOSURERESULT).
public sealed partial class Lowering
{
    private bool OverAppliedCallReturnsOwnedStageClosure(Expr rootExpr, int argumentCount, TypeRef callResultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OVERAPPLIEDSTAGECLOSURERESULT") is not null
            || !GeneralRcEnabled
            || argumentCount < 2
            || Prune(callResultType) is not TypeRef.TFun
            || !TryResolveKnownFunctionLabel(rootExpr, out _)
            || StageClosureLabels(rootExpr, argumentCount, dictionaryEntry: false) is not { } labels)
        {
            return false;
        }

        string stage = labels[^2];
        string result = labels[^1];
        return _bodyRuntimeManagedByLabel.TryGetValue(stage, out bool stageReturnsCounted)
            && stageReturnsCounted
            && BuildsOnlyCountedClosuresOf(stage, result)
            && _retainsOrCopiesEveryCaptureLabels.Contains(result)
            && !_sharesSomeCaptureLabels.Contains(result)
            && !AppliedResultMayBorrowEnvironment(result);
    }

    private bool CallResultIsRuntimeManaged(Expr rootExpr, int argumentCount, TypeRef callResultType)
        => IsDirectRuntimeManagedFunctionCall(rootExpr, argumentCount, callResultType)
            || AppliedLambdaResultRuntimeManaged(rootExpr, argumentCount, callResultType)
            || OverAppliedCallReturnsOwnedStageClosure(rootExpr, argumentCount, callResultType)
            || LetBoundStageCallReturnsOwnedClosure(rootExpr, argumentCount, callResultType);
}
