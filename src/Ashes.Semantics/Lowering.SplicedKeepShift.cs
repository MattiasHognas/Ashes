namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // Instructions a successor's lowering puts behind an earlier one (the reference an arena cell
    // keeps to a matched part, the release of an earlier round's head) move every instruction after
    // them, and with those the places recorded for the owners of names a match bound out of the
    // loop's parameter. Such an owner's retain is spliced in where its name is stored: at the old
    // place, in front of the match, it read the name before the round stored it, retained nothing or
    // the value of the round before, and its release took a reference the state still needed
    // (GRC_NO_SPLICEDKEEPSHIFT).
    private void InsertBehindRecorded(int index, List<IrInst> instructions)
    {
        _inst.InsertRange(index + 1, instructions);
        if (Environment.GetEnvironmentVariable("GRC_NO_SPLICEDKEEPSHIFT") is null)
        {
            ShiftRecordedInstructionIndices(index, instructions.Count);
        }
    }
}
