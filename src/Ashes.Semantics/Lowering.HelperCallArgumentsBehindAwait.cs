namespace Ashes.Semantics;

// A call of an async `let recursive` helper answers a task and is awaited where it stands. The task's
// frame borrows the arguments: the loop takes its own references when it starts. The call, though,
// released an argument it owned right behind the call itself, since a task's type says nothing of what
// the frame holds (`loop(3)(fill(2)([]))` as the last argument of a list type), and the loop read the
// freed cells. The await goes in front of what the call emits behind it, so the arguments are released
// once the loop has ended (GRC_NO_HELPERCALLARGUMENTSBEHINDAWAIT).
public sealed partial class Lowering
{
    private int EmitAwaitOfHelperTask(int taskTemp)
    {
        int resultTemp = NewTemp();
        IrInst wait = _inCoroutineBody
            ? new IrInst.AwaitTask(resultTemp, taskTemp)
            : new IrInst.RunTask(resultTemp, taskTemp);
        int call = _inst.FindLastIndex(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(taskTemp));
        if (!RuleSwitches.HELPERCALLARGUMENTSBEHINDAWAIT
            || call < 0
            || _inst[call] is not (IrInst.CallClosure or IrInst.CallKnown)
            || !_inst.Skip(call + 1).Any(instruction => instruction is IrInst.RcDrop { RuntimeManaged: true } || IsStructuralDropCall(instruction)))
        {
            Emit(wait);
            return resultTemp;
        }

        int behind = AwaitPositionBehindOwnerSlotStores(call + 1);
        _inst.Insert(behind, wait with { Location = _inst[call].Location });
        ShiftRecordedInstructionIndices(behind, 1);
        return resultTemp;
    }

    // The call may first park a handed-over argument in an owner slot (a store, and a clear under the
    // callee's adoption flag). Those stores stay in front of the await: the frame's dropper releases
    // what the owner slots hold when the task is given up while it waits, and a reference living only
    // in a saved temporary is released by no one (GRC_NO_OWNERSLOTSAHEADOFHELPERAWAIT). The position
    // answered is the last one behind such a run that no branch of the run jumps across.
    private int AwaitPositionBehindOwnerSlotStores(int start)
    {
        if (!RuleSwitches.OWNERSLOTSAHEADOFHELPERAWAIT)
        {
            return start;
        }

        int position = start;
        HashSet<string> pendingLabels = new(StringComparer.Ordinal);
        for (int index = start; index < _inst.Count; index++)
        {
            switch (_inst[index])
            {
                case IrInst.StoreLocal or IrInst.LoadConstInt:
                    break;
                case IrInst.JumpIfFalse branch:
                    pendingLabels.Add(branch.Target);
                    break;
                case IrInst.Label label when pendingLabels.Remove(label.Name):
                    break;
                default:
                    return position;
            }

            if (pendingLabels.Count == 0)
            {
                position = index + 1;
            }
        }

        return position;
    }

    private static bool IsStructuralDropCall(IrInst instruction)
        => instruction is IrInst.CallKnown known && known.FuncLabel.StartsWith("__rcdrop", StringComparison.Ordinal);
}
