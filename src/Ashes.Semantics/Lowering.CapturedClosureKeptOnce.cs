namespace Ashes.Semantics;

/// <summary>
/// A counted closure a function captured, handed to a call whose arena result may hold it
/// (<c>keep(i - 1)(pick(i)(shared)(b) :: acc)</c> beside a stored declining thunk, where <c>pick</c>
/// answers a pair of its closures). The call got an arena copy of it, with a copy of all its
/// environment holds: one a round of a loop, each kept as long as the accumulator, where the results
/// could share the one closure. The capture is the same closure in every round, so one reference,
/// taken when the first round hands it out, keeps it for them all. It goes onto an owner list as any
/// owner behind an arena value does, released when the function returns or handed on with a result
/// that holds the closure (<c>GRC_NO_CAPTUREDCLOSUREKEPTONCE</c> copies it every time).
/// </summary>
public sealed partial class Lowering
{
    private bool TryKeepCapturedClosureOnce(int closureTemp, TypeRef closureType, int holderTemp, int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDCLOSUREKEPTONCE") is not null
            || Environment.GetEnvironmentVariable("GRC_NO_DEMOTEDCLOSUREKEPTOWNER") is not null
            || !UnifiedKeptOwnersEnabled
            || !GeneralRcEnabled
            || holderTemp < 0
            || _inCoroutineBody
            || !IsReadOfFunctionCapture(closureTemp))
        {
            return false;
        }

        int slot = NewLocal();
        int keptSlot = NewLocal();
        string doneLabel = NewLabel("rc_arena_closure_demote_done");
        string pushLabel = NewLabel("captured_closure_not_kept_yet");
        Emit(new IrInst.StoreLocal(slot, closureTemp));
        EmitSkipUnlessReferenceCounted(closureTemp, doneLabel);

        // The list holds this one closure or nothing: where it is not empty it keeps it already.
        int keptTemp = NewTemp();
        Emit(new IrInst.LoadLocal(keptTemp, keptSlot));
        EmitSkipUnlessPresent(keptTemp, pushLabel);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(pushLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, closureTemp, RuntimeManaged: true));
        EmitParkClosureReference(retainedTemp, keptSlot);
        Emit(new IrInst.Label(doneLabel));
        Emit(new IrInst.LoadLocal(resultTemp, slot));
        NoteRoundParkList(keptSlot, closureType);
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            keptSlot, new TypeRef.TList(closureType), Loop: null, Branches: [], HandedOwnersOf: holderTemp));
        return true;
    }

    // A word of the running function's own environment, which no instruction replaces.
    private bool IsReadOfFunctionCapture(int temp)
        => DefinitionOf(temp) switch
        {
            IrInst.LoadEnv => true,
            IrInst.Borrow borrow => IsReadOfFunctionCapture(borrow.SourceTemp),
            _ => false,
        };
}
