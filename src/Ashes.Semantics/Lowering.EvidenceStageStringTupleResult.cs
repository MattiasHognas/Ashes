namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool EvidenceStageStringTupleResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGESTRINGTUPLERESULT") is null;

    // A tuple of scalars and strings asks for its stages as a string result does: a counted tuple
    // holds references of its own to its parts, and an arena tuple is copied into the arena with
    // its strings, so neither holds anything of the stages released behind it.
    private bool RequestsStringTupleStageHandOver(TypeRef resultType)
        => GeneralRcEnabled
            && StaticEvidenceClosureSlotEnabled
            && StaticEvidenceResultHandOverEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && EvidenceStageStringTupleResultEnabled
            && Prune(resultType) is TypeRef.TTuple tuple
            && tuple.Elements.Any(element => Prune(element) is TypeRef.TStr)
            && tuple.Elements.All(element => Prune(element)
                is TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune);

    // An arena tuple's string parts may be strings a stage captured, borrowed rather than owned, so
    // the tuple is copied into the arena with them before the stages are released.
    private int CopyCountedStringPartsOfArenaTuple(int resultTemp, TypeRef resultType, bool copies)
    {
        if (!copies)
        {
            return resultTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string doneLabel = NewLabel("evidence_tuple_result_counted");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
        string arenaLabel = NewLabel("evidence_tuple_result_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        int copyTemp = EmitDeepCopy(resultTemp, Prune(resultType), IrInst.CopyOutPurpose.ArenaResultBoundary);
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        int copiedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copiedTemp, resultSlot));
        return copiedTemp;
    }
}
