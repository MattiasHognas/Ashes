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
        if (Environment.GetEnvironmentVariable("GRC_NO_HELPERCALLARGUMENTSBEHINDAWAIT") is not null
            || call < 0
            || _inst[call] is not (IrInst.CallClosure or IrInst.CallKnown)
            || !_inst.Skip(call + 1).Any(instruction => instruction is IrInst.RcDrop { RuntimeManaged: true } || IsStructuralDropCall(instruction)))
        {
            Emit(wait);
            return resultTemp;
        }

        _inst.Insert(call + 1, wait with { Location = _inst[call].Location });
        ShiftRecordedInstructionIndices(call + 1, 1);
        return resultTemp;
    }

    private static bool IsStructuralDropCall(IrInst instruction)
        => instruction is IrInst.CallKnown known && known.FuncLabel.StartsWith("__rcdrop", StringComparison.Ordinal);
}
