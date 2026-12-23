namespace Ashes.Semantics;

/// <summary>
/// A closure whose counted copy is decided at run time declined when a closure it captures lies in
/// the arena: the copy would share that capture. A function returning such a closure over the arena
/// copy of a closure it owns (<c>if c then wrap(g)("x") else given (x) -> g(x) + "c"</c>, the
/// literal capturing an arena copy of <c>g</c>) then answered no caller that asked, and <c>g</c>,
/// which only the hand-over releases, stayed held with what it captured. The captured arena
/// closure is copied onto the counted heap by its own normalizer instead; when that copy would
/// share captures in its turn it is dropped again, with the copies made before it, and the closure
/// declines as before (<c>GRC_NO_ARENACAPTUREDCLOSURECOPY</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ArenaCapturedClosureCopyEnabled =>
        SharedCaptureCopyDeclineEnabled
        && Environment.GetEnvironmentVariable("GRC_NO_ARENACAPTUREDCLOSURECOPY") is null;

    // The checks and copies of the captures that must be counted, and the stores of every heap
    // capture into the target environment. Jumps to `sharedLabel` when the closure declines.
    private void EmitHolderClosureCaptureCopies(HolderClosurePlan plan, int[] captureTemps, int targetEnvTemp, string sharedLabel)
    {
        Dictionary<int, int> copySlots = [];
        foreach (HolderClosureCapture capture in plan.HeapCaptures.Where(capture => capture.MustBeCounted))
        {
            if (ArenaCapturedClosureCopyEnabled && Prune(capture.Type) is TypeRef.TFun)
            {
                copySlots[capture.EnvOffset] = NewLocal();
            }
            else
            {
                EmitSkipIfArenaValue(captureTemps[capture.EnvOffset / 8], sharedLabel);
            }
        }

        string builtLabel = NewLabel("holder_closure_captures_built");
        EmitArenaCapturedClosureCopies(copySlots, captureTemps, builtLabel, sharedLabel);
        foreach (HolderClosureCapture capture in plan.HeapCaptures)
        {
            int captureTemp = captureTemps[capture.EnvOffset / 8];
            int ownedTemp = !capture.MustBeCounted
                ? EmitRuntimeManagedTcoDeepCopy(captureTemp, capture.Type)
                : copySlots.TryGetValue(capture.EnvOffset, out int copySlot)
                    ? EmitCopyOrRetainOfCapturedClosure(captureTemp, copySlot)
                    : EmitRuntimeManagedNullableDup(captureTemp);
            Emit(new IrInst.StoreMemOffset(targetEnvTemp, capture.EnvOffset, ownedTemp));
        }
    }

    // Each captured closure lying in the arena is copied into its slot. A copy sharing captures is
    // dropped, and so are the copies before it, ahead of the jump to `sharedLabel`.
    private void EmitArenaCapturedClosureCopies(Dictionary<int, int> copySlots, int[] captureTemps, string builtLabel, string sharedLabel)
    {
        if (copySlots.Count == 0)
        {
            return;
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        foreach (int slot in copySlots.Values)
        {
            Emit(new IrInst.StoreLocal(slot, zeroTemp));
        }

        string failedLabel = NewLabel("holder_closure_capture_copy_shares");
        foreach ((int envOffset, int slot) in copySlots.OrderBy(entry => entry.Key))
        {
            int captureTemp = captureTemps[envOffset / 8];
            string nextLabel = NewLabel("holder_closure_capture_counted");
            EmitSkipUnlessPresent(captureTemp, nextLabel);
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, captureTemp));
            int arenaTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(arenaTemp, countedTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(arenaTemp, nextLabel));
            int copyTemp = NewTemp();
            Emit(new IrInst.CopyOutClosure(copyTemp, captureTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
            EmitSharedCaptureCopyDecline(copyTemp, failedLabel);
            Emit(new IrInst.StoreLocal(slot, copyTemp));
            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Jump(builtLabel));
        Emit(new IrInst.Label(failedLabel));
        foreach (int slot in copySlots.Values)
        {
            string absentLabel = NewLabel("holder_closure_capture_copy_absent");
            int madeTemp = NewTemp();
            Emit(new IrInst.LoadLocal(madeTemp, slot));
            EmitSkipUnlessPresent(madeTemp, absentLabel);
            Emit(new IrInst.RcDrop(madeTemp, "Function", RuntimeManaged: true));
            Emit(new IrInst.Label(absentLabel));
        }

        Emit(new IrInst.Jump(sharedLabel));
        Emit(new IrInst.Label(builtLabel));
    }

    // The copy made of the captured closure, or a reference to the closure when it was counted.
    private int EmitCopyOrRetainOfCapturedClosure(int captureTemp, int copySlot)
    {
        int resultSlot = NewLocal();
        int madeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(madeTemp, copySlot));
        Emit(new IrInst.StoreLocal(resultSlot, madeTemp));
        string doneLabel = NewLabel("holder_closure_capture_copied");
        string retainLabel = NewLabel("holder_closure_capture_retained");
        EmitSkipUnlessPresent(madeTemp, retainLabel);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(retainLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitRuntimeManagedNullableDup(captureTemp)));
        Emit(new IrInst.Label(doneLabel));
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, resultSlot));
        return ownedTemp;
    }
}
