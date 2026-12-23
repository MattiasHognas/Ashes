namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The loop's result at the exit whose parameter releases are being emitted, or -1.
    private int _loopExitResultTemp = -1;

    // A parameter the function alone holds is kept at the exit when the result may reach it through
    // an arena closure the loop built. A result that is one of the closures the loop was entered
    // with (`if i <= 0 then w`, in the first turn or with `w` handed on unchanged) existed before the
    // function ran, so it points at nothing the function made since: a parameter that no longer
    // holds the value it was entered with (the counted copy the entry made of an arena closure, or
    // a later turn's value) is released. Kept, the copy was released by nobody: a loop handed an
    // arena copy of a closure left that copy and everything it captured behind in every call that
    // took no turn (GRC_NO_LOOPEXITENTRYRESULT).
    private void EmitReleaseBehindEntryResult(TcoContext tco, int slot, int parameterTemp, string releaseLabel)
    {
        if (_loopExitResultTemp < 0
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITENTRYRESULT") is not null)
        {
            return;
        }

        Dictionary<string, Func<int>> entries = new(StringComparer.Ordinal);
        AddLoopEntryClosureSources(tco, entries, includeCounted: true);

        // Only a value read where the loop was entered: the direct argument's saved slot, or the
        // environment an earlier curried parameter came from.
        foreach (int other in tco.ParamSlots)
        {
            if (other != 1 && EntryEnvironmentIndexOf(other) is null)
            {
                entries.Remove("loop entry " + other.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        if (!entries.TryGetValue("loop entry " + slot.ToString(System.Globalization.CultureInfo.InvariantCulture), out Func<int>? own))
        {
            return;
        }

        string unchangedLabel = NewLabel("loop_exit_parameter_as_entered");
        int changedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(changedTemp, own(), parameterTemp));
        Emit(new IrInst.JumpIfFalse(changedTemp, unchangedLabel));
        foreach (Func<int> load in entries.Values)
        {
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, load(), _loopExitResultTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, releaseLabel));
        }

        Emit(new IrInst.Label(unchangedLabel));
    }
}
