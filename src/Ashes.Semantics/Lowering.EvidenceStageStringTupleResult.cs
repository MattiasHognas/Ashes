namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool EvidenceStageStringTupleResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGESTRINGTUPLERESULT") is null;

    private static bool EvidenceStageClosureTupleResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGECLOSURETUPLERESULT") is null;

    // An arena closure part is copied through its label's twin as a counted one is: its environment
    // may borrow the stages', and the copy holds arena copies of the captures instead.
    private static bool ArenaClosurePartCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGEARENACLOSUREPARTCOPY") is null;

    private readonly HashSet<string> _arenaAcceptingClosureCopyDispatchers = new(StringComparer.Ordinal);

    // A dispatcher copying a closure of the type whether it is counted or an arena closure.
    private string ArenaAcceptingClosureCopyDispatcherLabel(TypeRef type)
    {
        TypeRef resolved = ResolveTypeDeep(type);
        string key = "arena-accepting " + Pretty(resolved);
        if (_arenaClosureCopyDispatchers.TryGetValue(key, out (string Label, TypeRef Type) existing))
        {
            return existing.Label;
        }

        string label = $"__arena_closure_copy_{_arenaClosureCopyDispatchers.Count}";
        _arenaClosureCopyDispatchers[key] = (label, resolved);
        _arenaAcceptingClosureCopyDispatchers.Add(label);
        return label;
    }

    // A tuple of scalars, strings and closures asks for its stages as a string result does: a
    // counted tuple holds references of its own to its parts, and an arena tuple is copied into
    // the arena with its strings and closures, so neither holds anything of the stages released
    // behind it. A closure part with no arena copy keeps the stages.
    private bool RequestsStringTupleStageHandOver(TypeRef resultType)
        => GeneralRcEnabled
            && StaticEvidenceClosureSlotEnabled
            && StaticEvidenceResultHandOverEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && EvidenceStageStringTupleResultEnabled
            && Prune(resultType) is TypeRef.TTuple tuple
            && tuple.Elements.Any(element => Prune(element) is TypeRef.TStr || IsArenaCopiedClosurePart(element))
            && tuple.Elements.All(element => IsArenaCopiedClosurePart(element) || Prune(element)
                is TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune);

    private bool IsArenaCopiedClosurePart(TypeRef element)
        => EvidenceStageClosureTupleResultEnabled
            && ArenaClosureTwinEnabled
            && Prune(element) is TypeRef.TFun
            && !ContainsUnresolvedLayoutType(element, []);

    private int ReleaseRequestedChainStages(List<(int Stage, int MaskCell)> requestedStages, bool stringResult, bool tupleResult, int resultTemp, TypeRef resultType)
    {
        ReceiveUnknownStageOwners(resultTemp);
        return tupleResult && requestedStages.Count > 0
            ? Prune(resultType) is TypeRef.TTuple
                ? ReleaseRequestedStagesBehindTuple(requestedStages, resultTemp, resultType)
                : ReleaseRequestedStagesBehindConstructor(requestedStages, resultTemp, resultType)
            : ReleaseRequestedEvidenceStages(requestedStages, stringResult, resultTemp);
    }

    // The requested stages' releases behind a tuple result, copied into the arena first when it is
    // an arena tuple; the stages are kept when a closure part could not be copied.
    private int ReleaseRequestedStagesBehindTuple(List<(int Stage, int MaskCell)> requestedStages, int resultTemp, TypeRef resultType)
    {
        TypeRef.TTuple tuple = (TypeRef.TTuple)Prune(resultType);
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        int releaseSlot = NewLocal();
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(releaseSlot, oneTemp));
        string countedLabel = NewLabel("evidence_tuple_result_counted");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
        string arenaLabel = NewLabel("evidence_tuple_result_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(countedLabel));
        Emit(new IrInst.Label(arenaLabel));
        int copyTemp = tuple.Elements.Any(element => Prune(element) is TypeRef.TFun)
            ? CopyArenaTupleWithClosureParts(resultTemp, tuple, releaseSlot)
            : EmitDeepCopy(resultTemp, tuple, IrInst.CopyOutPurpose.ArenaResultBoundary);
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(countedLabel));
        string keptLabel = NewLabel("evidence_tuple_result_stages_kept");
        int releaseTemp = NewTemp();
        Emit(new IrInst.LoadLocal(releaseTemp, releaseSlot));
        Emit(new IrInst.JumpIfFalse(releaseTemp, keptLabel));
        foreach ((int stage, int maskCell) in requestedStages)
        {
            ReleaseHandedOverEvidenceStage(stage, maskCell);
        }

        Emit(new IrInst.Label(keptLabel));
        int copiedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copiedTemp, resultSlot));
        return copiedTemp;
    }

    // A new arena tuple of the parts: strings copied, closures copied through their label's twin.
    private int CopyArenaTupleWithClosureParts(int tupleTemp, TypeRef.TTuple tuple, int releaseSlot)
    {
        int dest = NewTemp();
        Emit(new IrInst.Alloc(dest, tuple.Elements.Count * 8));
        for (int i = 0; i < tuple.Elements.Count; i++)
        {
            int field = NewTemp();
            Emit(new IrInst.LoadMemOffset(field, tupleTemp, i * 8));
            TypeRef element = Prune(tuple.Elements[i]);
            int stored = element switch
            {
                TypeRef.TStr => EmitDeepCopy(field, element, IrInst.CopyOutPurpose.ArenaResultBoundary),
                TypeRef.TFun => CopyClosurePartOrKeepStages(field, element, releaseSlot),
                _ => field,
            };
            Emit(new IrInst.StoreMemOffset(dest, i * 8, stored));
        }

        return dest;
    }

    // An arena closure part may borrow the stages' environments and a counted one is the stage's
    // own reference, so either keeps the stages unless the label's twin copies it into the arena.
    private int CopyClosurePartOrKeepStages(int closureTemp, TypeRef type, int releaseSlot)
    {
        int partSlot = NewLocal();
        Emit(new IrInst.StoreLocal(partSlot, closureTemp));
        string keptLabel = NewLabel("evidence_tuple_closure_part_kept");
        string doneLabel = NewLabel("evidence_tuple_closure_part_copied");
        if (!ArenaClosurePartCopyEnabled)
        {
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, closureTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, keptLabel));
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = NewTemp();
        string dispatcher = ArenaClosurePartCopyEnabled ? ArenaAcceptingClosureCopyDispatcherLabel(type) : ArenaClosureCopyDispatcherLabel(type);
        Emit(new IrInst.CallKnown(copyTemp, dispatcher, zeroTemp, closureTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, keptLabel));
        Emit(new IrInst.StoreLocal(partSlot, copyTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keptLabel));
        int keepTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(keepTemp, 0));
        Emit(new IrInst.StoreLocal(releaseSlot, keepTemp));
        Emit(new IrInst.Label(doneLabel));
        int partTemp = NewTemp();
        Emit(new IrInst.LoadLocal(partTemp, partSlot));
        return partTemp;
    }
}
