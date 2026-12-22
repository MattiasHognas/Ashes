using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A call applying several arguments to a closure this lowering cannot name (`f(n)("q")`, `f` a
    // pattern binding of a pair's part) called each stage bare: a stage building its successor as a
    // fresh reference-counted closure hands it over only to a caller that asks, so the successor,
    // its environment and every reference that holds stayed live. Each stage before the last is
    // asked for its closure whole, and one handed over is kept in an owned slot released at the
    // function's exit or the loop's back edge, as a known callee's stage is. Only a call whose
    // final result holds no closure asks: such a result is copied or cloned out of the
    // environment it was built from, which is what the release of a known callee's stages relies
    // on too; a stage handing nothing over leaves the mask clear and stays the value it was
    // (GRC_NO_CLOSUREVARIABLESTAGEREQUEST).
    private static bool ClosureVariableStageRequestEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREVARIABLESTAGEREQUEST") is null;

    private bool AsksClosureVariableStage(Expr rootExpr, int argumentCount, int index, TypeRef stageResultType)
    {
        if (!ClosureVariableStageRequestEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || CallRoot(rootExpr) is not Expr.Var
            || TryResolveKnownFunctionLabel(rootExpr, out _))
        {
            return false;
        }

        TypeRef final = Prune(stageResultType);
        for (int remaining = argumentCount - 1 - index; remaining > 0; remaining--)
        {
            if (final is not TypeRef.TFun stage)
            {
                return false;
            }

            final = Prune(stage.Ret);
        }

        return !ContainsUnresolvedLayoutType(final, [])
            && ResultCopyHoldsNoClosure(final, new HashSet<string>(StringComparer.Ordinal));
    }
}
