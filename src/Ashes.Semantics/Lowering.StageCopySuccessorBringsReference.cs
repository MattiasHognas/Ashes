namespace Ashes.Semantics;

/// <summary>
/// A successor of a loop's closure parameter that is the counted copy made of a stage call's
/// arena closure where it is passed (<c>pong(i + 1)(n)(cl(tx(i)))</c>,
/// <c>swapping(i + 1)(n)(g)(adder(churn(2)([]))(i))</c>, <c>GRC_NO_SUCCESSORSTAGECLOSURECOPY</c>)
/// is read out of the copy's slot, so a back edge took it for neither a retain nor a call's
/// result and retained it for the slot that holds the parameter's reference: the copy's own
/// reference was released by no one, one closure with what it captured each round. Both back
/// edges ask the one question, whether the successor brings the reference of its stage copy: the
/// one of an arena-kept parameter with an owned slot and the one of a counted closure slot stored
/// where nothing is normalized. When the copy was made on this round the slot takes its reference
/// as it is; a closure that was counted before the copy is treated as before, since something
/// else may hold it. A parameter that has both slots gives the reference to its counted closure
/// slot, as it does with a call's result, and a retain to the owned slot: a normalizing back edge
/// stores the successor in the counted slot as it is
/// (<c>GRC_NO_STAGECOPYSUCCESSORBRINGSREFERENCE</c>).
/// </summary>
public sealed partial class Lowering
{
    // The local that is set when the successor is a copy made for it, or -1.
    private int StageCopyMadeFlagOfSuccessor(int successorTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECOPYSUCCESSORBRINGSREFERENCE") is null
            && DefinitionOf(successorTemp) is IrInst.LoadLocal read
            && _stageClosureResultCopies.Contains(read)
                ? LetStageCopyMadeFlagOf(successorTemp, 0)
                : -1;

    // The reads of a copy whose reference a slot has taken: one successor handed to two positions
    // has the one reference to give, and the second slot retains.
    private readonly HashSet<IrInst> _stageCopyReferencesTaken = new(ReferenceEqualityComparer.Instance);

    // Jumps to `broughtLabel` when the successor's copy was made on this round, so that the
    // reference the copy came with is the one the slot holds.
    private void EmitJumpWhenStageCopyMadeForSuccessor(int successorTemp, string broughtLabel)
    {
        int madeFlagSlot = StageCopyMadeFlagOfSuccessor(successorTemp);
        if (madeFlagSlot < 0 || !_stageCopyReferencesTaken.Add(DefinitionOf(successorTemp)!))
        {
            return;
        }

        string notMadeLabel = NewLabel("successor_stage_copy_not_made");
        int madeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(madeTemp, madeFlagSlot));
        Emit(new IrInst.JumpIfFalse(madeTemp, notMadeLabel));
        Emit(new IrInst.Jump(broughtLabel));
        Emit(new IrInst.Label(notMadeLabel));
    }
}
