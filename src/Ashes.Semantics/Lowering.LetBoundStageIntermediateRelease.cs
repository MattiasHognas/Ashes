using Ashes.Frontend;

namespace Ashes.Semantics;

// A call through a let-bound stage applying more than one argument (`let g = pair(xs) in
// g(2)(7)`) applied the closure `g(2)` built and left it unreleased: the stage release is asked of
// known functions only, and the closure is no result of the call, so no owner held it. When the
// closure an intermediate application returns is one the let-bound stage rule hands its caller
// owned (counted, every capture retained or copied, its applied result borrowing nothing of its
// environment), the call releases it once the final result is settled
// (GRC_NO_LETBOUNDSTAGEINTERMEDIATERELEASE).
public sealed partial class Lowering
{
    private void ReleaseLetBoundStageIntermediates(Expr rootExpr, List<int> stageTemps, int emittedBefore)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDSTAGEINTERMEDIATERELEASE") is not null
            || stageTemps.Count == 0
            || _inst.Count != emittedBefore)
        {
            return;
        }

        TypeRef functionType = new TypeRef.TFun(NewTypeVar(), NewTypeVar());
        for (int i = 0; i < stageTemps.Count; i++)
        {
            if (!StageHeldByOwnedSlot(stageTemps[i])
                && LetBoundStageCallReturnsOwnedClosure(rootExpr, i + 1, functionType))
            {
                Emit(new IrInst.RcDrop(stageTemps[i], "Function", RuntimeManaged: true));
            }
        }
    }
}
