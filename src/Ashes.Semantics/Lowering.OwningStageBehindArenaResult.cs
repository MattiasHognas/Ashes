using Ashes.Frontend;

namespace Ashes.Semantics;

// A curry stage that owns what it captured (a counted copy of an argument its caller built in the
// arena) is released once the final call's result is settled. A result left in the arena may
// point into such a capture without a reference of its own: `loop(0)(n)(churn(2)([]))(Fn(..))`
// returning `Cell(prev)`, a cell of a type holding a declined closure, pointed at the list the
// stage holding `prev` owned, and the caller read it after the stage was released. When the
// result's type can hold a part of an argument a stage holds, the release is decided where the
// call returns: an absent or reference-counted result owns what it holds and the stages are
// released at once, an arena result keeps them as the function's own, released at its return or
// its round's back edge, or handed to the caller with a result that reaches the call's
// (GRC_NO_OWNINGSTAGEBEHINDARENARESULT).
public sealed partial class Lowering
{
    // True when the stages were released or kept here.
    private bool KeepOwningStagesBehindArenaResult(Expr rootExpr, List<int> stageTemps, TypeRef rootType, (int Temp, TypeRef Type) result)
    {
        TypeRef resultType = Prune(result.Type);
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNINGSTAGEBEHINDARENARESULT") is not null
            || _inCoroutineBody
            || resultType is TypeRef.TFun or TypeRef.TNever
            || CanArenaReset(resultType)
            || !IntermediateStageReleaseApplies(rootExpr, stageTemps, resultType, dictionaryEntry: false, resultCopied: false)
            || StageClosureLabels(rootExpr, stageTemps.Count, dictionaryEntry: false) is not { } labels
            || !labels.Exists(StageOwnsRetainedOuterCaptures)
            || !ResultMayHoldStageArgument(rootType, stageTemps.Count, resultType))
        {
            return false;
        }

        string releaseLabel = NewLabel("owning_stage_result_owns_itself");
        string keepLabel = NewLabel("owning_stage_behind_arena_result");
        string doneLabel = NewLabel("owning_stage_settled");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, result.Temp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, releaseLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, result.Temp));
        Emit(new IrInst.JumpIfFalse(countedTemp, keepLabel));
        Emit(new IrInst.Label(releaseLabel));
        ReleaseIntermediateStageClosures(rootExpr, stageTemps, resultType);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keepLabel));
        KeepIntermediateStages(rootExpr, stageTemps, result.Temp, dictionaryEntry: false);
        Emit(new IrInst.Label(doneLabel));
        return true;
    }

    // Whether the result's type can hold a part of one of the arguments the stages were applied to:
    // the first `stageCount` parameters of the callee.
    private bool ResultMayHoldStageArgument(TypeRef rootType, int stageCount, TypeRef resultType)
    {
        TypeRef type = Prune(rootType);
        for (int stage = 0; stage < stageCount; stage++)
        {
            if (type is not TypeRef.TFun function)
            {
                return true;
            }

            TypeRef argument = Prune(function.Arg);
            if (!CanArenaReset(argument) && ResultTypeMayHoldPartOf(resultType, argument))
            {
                return true;
            }

            type = Prune(function.Ret);
        }

        return false;
    }
}
