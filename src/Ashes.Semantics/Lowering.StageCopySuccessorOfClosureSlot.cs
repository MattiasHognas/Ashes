namespace Ashes.Semantics;

/// <summary>
/// A successor that is the counted copy of a stage call's closure
/// (<c>swapping(i + 1)(n)(g)(adder(churn(2)([]))(i))</c>, the call's arena closure copied by
/// EmitStageClosureResultCopy) is read out of the copy's slot, so it is neither a retain nor a
/// call's result, and a counted closure slot stored at a back edge that normalizes nothing took
/// a retain of its own for it. The copy's reference had no other owner: one closure with all it
/// captured was left behind each round. The read of such a copy brings its reference when it is
/// counted, as a call's result does (<c>GRC_NO_STAGECOPYSUCCESSORBRINGSREFERENCE</c>).
/// </summary>
public sealed partial class Lowering
{
    private bool IsStageClosureCopySuccessor(int successorTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECOPYSUCCESSORBRINGSREFERENCE") is null
            && DefinitionOf(successorTemp) is IrInst.LoadLocal read
            && _stageClosureResultCopies.Contains(read);
}
