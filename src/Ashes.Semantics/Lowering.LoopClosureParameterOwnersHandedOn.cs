namespace Ashes.Semantics;

// A loop returning one of its closure parameters, or an arena wrapper over them (`if i <= 0 then w
// else go(i - 1)(b)(a)(given (u) -> a(u) + b(u))`), returns a value that borrows the references the
// loop keeps beside those parameters: the slot of each parameter's current closure and the lists
// its back edges parked replaced closures on (Lowering.OwnedClosureLoopParameter.cs,
// Lowering.ClosureSlotBackEdgeWithoutReset.cs). The exit kept them from release for the result and
// left them to nobody. They go to the caller that asks for the owners behind the closure, in the
// bag the kept-owner hand-over already fills; where nobody asks, they stay as they were
// (GRC_NO_LOOPCLOSUREPARAMETEROWNERSHANDEDON).
public sealed partial class Lowering
{
    private bool IsLoopClosureParameterOwner(GeneralRcOwnedSlot owned)
    {
        if (_borrowedResultLoop is not { } loop
            || !RuleSwitches.LOOPCLOSUREPARAMETEROWNERSHANDEDON)
        {
            return false;
        }

        if (_ownedClosureLoopParameters.TryGetValue(loop, out List<OwnedClosureParameter>? parameters)
            && parameters.Exists(parameter => parameter.OwnedSlot == owned.Slot || parameter.ParkSlot == owned.Slot))
        {
            return true;
        }

        foreach (((TcoContext parkLoop, _), int parkSlot) in _countedClosureSlotParks)
        {
            if (ReferenceEquals(parkLoop, loop) && parkSlot == owned.Slot)
            {
                return true;
            }
        }

        return false;
    }

    // What a returned closure's caller is handed of the slots the result reaches.
    private bool IsHandedOnBehindReturnedClosure(GeneralRcOwnedSlot owned, TypeRef resultType)
        => owned.HandedOwnersOf >= 0
            || IsOwnerBehindDeclinedClosure(owned, resultType)
            || IsReplacedCellOwner(owned)
            || IsParkedBorrowList(owned)
            || IsOverwrittenPredecessorList(owned)
            || IsLoopClosureParameterOwner(owned);
}
