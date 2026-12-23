namespace Ashes.Semantics;

/// <summary>
/// A successor of a loop's arena-kept closure parameter that is the counted copy made of a stage
/// call's arena closure where it is passed (<c>pong(i + 1)(n)(cl(tx(i)))</c>,
/// <c>GRC_NO_SUCCESSORSTAGECLOSURECOPY</c>) is read out of the copy's slot, so the back edge took
/// it for neither a retain nor a call's result and retained it for the parameter's slot: the
/// copy's own reference was released by no one, one closure with what it captured each round.
/// When the copy was made on this round the slot takes its reference as it is; a closure that was
/// counted before the copy is retained as before, since something else may hold it
/// (<c>GRC_NO_STAGECOPYSUCCESSOROFOWNEDPARAMETER</c>).
/// </summary>
public sealed partial class Lowering
{
    // The local that is set when the successor is a copy made for it, or -1.
    private int StageCopyMadeFlagOfSuccessor(int successorTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECOPYSUCCESSOROFOWNEDPARAMETER") is null
            && DefinitionOf(successorTemp) is IrInst.LoadLocal read
            && _stageClosureResultCopies.Contains(read)
                ? LetStageCopyMadeFlagOf(successorTemp, 0)
                : -1;

    // Leaves `takenSlot` holding the copy and jumps to `doneLabel` when the copy was made.
    private void EmitTakeStageCopyMadeForSuccessor(int successorTemp, int madeFlagSlot, int takenSlot, string doneLabel)
    {
        if (madeFlagSlot < 0)
        {
            return;
        }

        string notMadeLabel = NewLabel("owned_closure_parameter_copy_not_made");
        int madeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(madeTemp, madeFlagSlot));
        Emit(new IrInst.JumpIfFalse(madeTemp, notMadeLabel));
        Emit(new IrInst.StoreLocal(takenSlot, successorTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(notMadeLabel));
    }
}
