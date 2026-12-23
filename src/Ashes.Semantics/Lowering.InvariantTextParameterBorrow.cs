namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop on a worker thread that is handed its parent's text or bytes (the mapped input every
    // chunk of a parallel fold scans) cannot retain it: another thread's cell answers "not
    // reference-counted", and the loop's entry took a copy of the whole value instead, once per
    // call, so the workers together held as many copies of the input as there are workers. A
    // parameter every self call hands on unchanged needs no reference of its own: the caller keeps
    // the value alive for the call. Its slot keeps the caller's pointer and starts inactive when the
    // value is not reference-counted, so the exit releases nothing; a reference-counted one is
    // retained as before (GRC_NO_INVARIANTTEXTPARAMETERBORROW).
    private bool TryBorrowUncountedInvariantTextParameter(TcoContext tco, int slot, int sourceTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_INVARIANTTEXTPARAMETERBORROW") is not null
            || slot == 1
            || !_ownershipPlacementContext.MayExecuteAsParallelWorker
            || Prune(tco.GetRuntimeManagedType(slot)) is not (TypeRef.TStr or TypeRef.TBytes)
            || !tco.ParamFacts.TryGetValue(slot, out TcoParamStaticFacts? facts)
            || !facts.LoopInvariant)
        {
            return false;
        }

        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, sourceTemp));
        Emit(new IrInst.StoreLocal(tco.RuntimeManagedParamActiveSlots[slot], countedTemp));
        string doneLabel = NewLabel("rc_invariant_parameter_borrowed");
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.RcDup(NewTemp(), sourceTemp, RuntimeManaged: true));
        Emit(new IrInst.Label(doneLabel));
        return true;
    }
}
