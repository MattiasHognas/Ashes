using Ashes.Frontend;

namespace Ashes.Semantics;

// A dictionary call chain keeps the stages it applies when its result may point into them and no
// rule copies that result first: a generic function's `l(n)`, whose result is a pair holding a value
// of the function's own type variable, say. Applied unasked, each stage a callee keeps in an owned
// slot came back as a counted closure nothing owned, so every application left the closure, its
// environment and its captures live. Such a chain asks for each stage before the last argument, and
// a stage handed over is replaced by its arena copy running the twin of its label
// (Lowering.ArenaClosureTwin.cs): the counted stage is released right away and whatever the result
// points into is an arena value, as the chain's result is. A stage without a copy is kept as before
// (GRC_NO_CHAINSTAGEARENACOPY).
public sealed partial class Lowering
{
    private static bool ChainStageArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHAINSTAGEARENACOPY") is null;

    // What a dictionary call chain asks of its stages: a string result as an arena copy; whether the
    // intermediate-stage release leaves the stages to the chain; the results that are copied before
    // the stages are released (a string, a tuple or a constructor); whether the stages are asked
    // for whole and released behind the result; and whether they are replaced by arena copies.
    private readonly record struct ChainStageRequests(
        bool ArenaStringResult,
        bool StagesAskedFor,
        bool StringResult,
        bool TupleResult,
        bool HandOver,
        bool CopiesStages);

    private ChainStageRequests DecideChainStageRequests(Expr rootExpression, int dictionaryCount, int realArgumentCount, bool releasesIntermediateStages, TypeRef resultType)
    {
        bool arenaStringResult = realArgumentCount > 0 && RequestsStaticEvidenceStageHandOverForString(resultType);
        bool stagesAskedFor = dictionaryCount > 1 || !releasesIntermediateStages || !IntermediateStageReleaseAnswers(rootExpression, realArgumentCount);
        bool stringResult = arenaStringResult && stagesAskedFor;
        bool tupleResult = stagesAskedFor && realArgumentCount > 0
            && (RequestsStringTupleStageHandOver(resultType) || RequestsClosureConstructorStageHandOver(resultType));
        bool handOver = realArgumentCount > 0
            && (RequestsStaticEvidenceResultHandOver(resultType)
                || RequestsScalarChainStageHandOver(rootExpression, dictionaryCount, realArgumentCount, releasesIntermediateStages, resultType)
                || stringResult
                || tupleResult);
        bool copiesStages = CopiesChainStagesIntoArena(stagesAskedFor, handOver, realArgumentCount);
        return new ChainStageRequests(arenaStringResult, stagesAskedFor, stringResult, tupleResult, handOver, copiesStages);
    }

    // Whether a chain whose stages no other release answers for replaces them by arena copies.
    private bool CopiesChainStagesIntoArena(bool stagesAskedFor, bool requestsStageHandOver, int realArgumentCount)
        => ChainStageArenaCopyEnabled
            && stagesAskedFor
            && !requestsStageHandOver
            && realArgumentCount > 0
            && GeneralRcEnabled
            && ArenaClosureTwinEnabled
            && StaticEvidenceClosureSlotEnabled
            && StaticEvidenceResultHandOverEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && !_collectInferredTraitElaboration;

    // The stage the last dictionary application returned, replaced when the chain copies its stages:
    // it is then no longer the chain's to release.
    private int CopyEvidenceStageIntoArena(ChainStageRequests requests, int stageTemp, TypeRef? functionType, ref int maskCellTemp)
    {
        if (!requests.CopiesStages)
        {
            return stageTemp;
        }

        int applied = ReplaceHandedOverStageByArenaCopy(stageTemp, maskCellTemp, ChainStageType(functionType, 0));
        maskCellTemp = -1;
        return applied;
    }

    // The stage to apply: the arena copy of one handed over, its counted closure released, and the
    // stage itself when it was not handed over or its label has no copy.
    private int ReplaceHandedOverStageByArenaCopy(int stageTemp, int maskCellTemp, TypeRef stageType)
    {
        if (maskCellTemp < 0 || ResolveTypeDeep(stageType) is not TypeRef.TFun resolved)
        {
            return stageTemp;
        }

        int stageSlot = NewLocal();
        Emit(new IrInst.StoreLocal(stageSlot, stageTemp));
        string keptLabel = NewLabel("chain_stage_kept");
        int maskTemp = EmitHandOverMaskLoad(maskCellTemp);
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.AndInt(wholeTemp, maskTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, wholeTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, keptLabel));
        if (HasFreeTypeVariables(resolved))
        {
            _evidenceCaptureDispatcherTypes.Add(Pretty(resolved));
        }

        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(resolved), zeroTemp, stageTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        int appliedTemp = NewTemp();
        string uncopiedLabel = NewLabel("chain_stage_uncopied");
        Emit(new IrInst.JumpIfFalse(copiedTemp, uncopiedLabel));
        Emit(new IrInst.StoreLocal(stageSlot, copyTemp));
        Emit(new IrInst.RcDrop(stageTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Jump(keptLabel));
        Emit(new IrInst.Label(uncopiedLabel));
        KeepUncopiedChainStage(stageTemp, resolved, appliedTemp);
        Emit(new IrInst.Label(keptLabel));
        Emit(new IrInst.LoadLocal(appliedTemp, stageSlot));
        return appliedTemp;
    }

    // A stage handed over whose label has no arena copy is the chain's own and stays counted: its
    // reference goes onto a list the function keeps until it returns, or hands on with a result
    // that reaches the stage. Kept with no owner, the closure and its environment stayed on every
    // call (GRC_NO_UNCOPIEDCHAINSTAGEOWNER).
    private void KeepUncopiedChainStage(int stageTemp, TypeRef.TFun stageType, int appliedTemp)
    {
        if (UnifiedKeptOwnersEnabled && Environment.GetEnvironmentVariable("GRC_NO_UNCOPIEDCHAINSTAGEOWNER") is null)
        {
            KeepOwnerBehindArenaValue(stageTemp, stageType, appliedTemp);
        }
    }

    // The type of the stage behind the first `applied` real arguments.
    private TypeRef ChainStageType(TypeRef? functionType, int applied)
    {
        TypeRef stage = functionType is null ? new TypeRef.TNever() : Prune(functionType);
        for (int index = 0; index < applied; index++)
        {
            stage = stage is TypeRef.TFun function ? Prune(function.Ret) : new TypeRef.TNever();
        }

        return stage;
    }
}
