namespace Ashes.Semantics;

// A closure created in the body of another closure (`given (k) -> (given (j) -> nameOf(context))(k)`
// as a successor) captures a let-bound arena cell of the loop body only through that closure's
// environment, and it is created only when that closure runs. When every capturing closure of the
// loop body is a successor that nothing in the iteration calls, or a closure created on the
// reference-counted heap with its captures copied into an environment of its own, the outer
// closure runs only as such a copy (for a successor, the one the back edge makes),
// whose environment holds a copy of the cell of its own:
// the nested closure never reads the arena cell, and the cell's retains are released at the back
// edge as for the outer closure alone (GRC_NO_NESTEDCELLCLOSURE).
public sealed partial class Lowering
{
    private static bool NestedCellClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDCELLCLOSURE") is null;

    private bool SettleNestedCellClosure(
        int closureTemp,
        List<IrInst> body,
        List<(string Label, int ClosureTemp, List<IrInst> Body)> closures,
        int[] newArgTemps,
        TcoContext tco)
    {
        if (!NestedCellClosureRuleEnabled || ReferenceEquals(body, _inst))
        {
            return false;
        }

        if (IsFrameBoundNestedClosure(closureTemp, body))
        {
            _settledCellClosures.Add((body, closureTemp));
            return true;
        }

        bool anyInBody = false;
        foreach ((string label, int temp, List<IrInst> closureBody) in closures)
        {
            if (!ReferenceEquals(closureBody, _inst))
            {
                continue;
            }

            if (!IsSuccessorOnlyArenaClosure(temp, closureBody, newArgTemps, tco)
                && !(CallOnlyCellClosureRuleEnabled && IsCountedCellClosureOfBody(label, temp)))
            {
                return false;
            }

            anyInBody = true;
        }

        if (!anyInBody)
        {
            return false;
        }

        _settledCellClosures.Add((body, closureTemp));
        return true;
    }

    // A nested closure created on its body's stack frame (`given (k) -> (given (j) -> nameOf(context))(k)`
    // applied in place) ends with each run of the closure creating it, whose own capture of the cell
    // is accounted for as a capturer of the loop body; its results are handed over as values of
    // their own (GRC_NO_FRAMEBOUNDNESTEDCELLCLOSURE).
    private static bool IsFrameBoundNestedClosure(int closureTemp, List<IrInst> body)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_FRAMEBOUNDNESTEDCELLCLOSURE") is not null)
        {
            return false;
        }

        int creations = 0;
        foreach (IrInst instruction in body)
        {
            if (!StateMachineTransform.GetDefinedTemps(instruction).Contains(closureTemp))
            {
                continue;
            }

            if (instruction is not IrInst.MakeClosureStack { ReturnsRuntimeManaged: true })
            {
                return false;
            }

            creations++;
        }

        return creations == 1;
    }
}
