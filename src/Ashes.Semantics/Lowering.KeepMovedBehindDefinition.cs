namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A reference taken or released for a part stands behind the instruction defining the part,
    // which may be far above the end of the body: the instructions are emitted at the end and moved
    // there. The places recorded for the duplicates of the pattern bindings, inserted once the loop's
    // parameters have settled, move with everything below. Left where they were, the duplicate of a
    // later arm's binding stood outside its arm, in front of the read binding it, and took a
    // reference to what the slot held from the round before: arena memory already given back
    // (GRC_NO_MOVEDKEEPSHIFTSPLACES).
    private void MoveEmittedBehind(int emitted, int definitionIndex)
    {
        List<IrInst> moved = _inst.GetRange(emitted, _inst.Count - emitted);
        _inst.RemoveRange(emitted, moved.Count);
        _inst.InsertRange(definitionIndex + 1, moved);
        if (Environment.GetEnvironmentVariable("GRC_NO_MOVEDKEEPSHIFTSPLACES") is null)
        {
            ShiftRecordedInstructionIndices(definitionIndex, moved.Count);
        }
    }
}
