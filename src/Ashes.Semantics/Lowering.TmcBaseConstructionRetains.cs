namespace Ashes.Semantics;

/// <summary>
/// The base case of a tail-modulo-cons producer built in the arena around a loop parameter's read
/// (`| [] -> [(slot, [target])]`): the construction retained `target` for the arena cell, and the
/// close-out copies the base value onto the counted heap on both of its branches, the copy taking a
/// reference of its own. The arena cell's retain was released by nothing, so the string stayed
/// behind once per call.
///
/// The close-out's copy borrows the arena cells' children as a loop result's copy does, so the
/// construction's retains of loop-parameter reads are withdrawn the same way
/// (`GRC_NO_TMCBASECELLRETAINS`).
/// </summary>
public sealed partial class Lowering
{
    private void WithdrawTmcBaseConstructionRetains(TcoContext tco, int bodyTemp, bool bodyRuntimeManaged)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_TMCBASECELLRETAINS") is not null
            || bodyRuntimeManaged
            || tco.ResultType is not { } resultType
            || !(IsGeneralRcValueType(Prune(resultType)) || OwnsBorrowedTmcListBase(tco, bodyRuntimeManaged)))
        {
            return;
        }

        WithdrawLoopParameterRetainsOfCopiedCells(bodyTemp, LoopParametersOf(tco));
    }
}
