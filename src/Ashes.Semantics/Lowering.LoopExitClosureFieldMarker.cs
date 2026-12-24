namespace Ashes.Semantics;

// `if i <= 0 then match b with | Full(xs, f) -> Full(xs)(f) ..` in a loop over a counted `b`: the
// arena cell the exit builds takes a duplicate of each name matched out of the parameter. The list's
// goes to an owned slot, released once the return's copy holds a reference of its own
// (HandFreshConstructorChildrenToOwnedSlots); the closure's had no owner, since a function is not a
// type a borrowed parameter is retained by, and every call left the closure and what it captures
// behind. In a constructor a loop returns, the closure's duplicate goes to an owned slot the same way
// (GRC_NO_LOOPEXITCLOSUREFIELDMARKER).
public sealed partial class Lowering
{
    private bool IsClosureFieldOfLoopExitCell(TypeRef fieldType)
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITCLOSUREFIELDMARKER") is null
            && Prune(fieldType) is TypeRef.TFun
            && _tcoCtx is { InTailPosition: true }
            && _backEdgeArgumentPosition is null
            && _tcoArgumentDestination is null
            && _callArgumentRetainFrame is null;

    // The same in a tuple the loop answers (`match (mk(n), b) with | (f, g) -> if n <= 0 then (f, g)
    // else ..`): the other parts become arena copies once their owner is placed, and a closure of a
    // type the closure data gate declines has no such copy. Its duplicate goes to an owned slot
    // (GRC_NO_LOOPRESULTTUPLEMATCHEDCLOSURE).
    private void KeepMatchedClosuresOfLoopResultTuple(
        List<(int Temp, TypeRef Type)> duplicates,
        bool runtimeManaged,
        bool tailPosition,
        bool copiedSuccessor)
    {
        if (runtimeManaged
            || copiedSuccessor
            || !BuildsLoopResultAggregate(tailPosition)
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTTUPLEMATCHEDCLOSURE") is not null)
        {
            return;
        }

        foreach ((int temp, TypeRef type) in duplicates)
        {
            if (DeclinedClosedFunctionType(type) is { } function
                && IsArenaCellPatternOwnerMarker(temp)
                && !_handedOverMarkerSlots.Exists(marker => marker.MarkerTemp == temp && ReferenceEquals(marker.Body, _inst)))
            {
                HandArenaCellMarkerToOwnedSlot(temp, function);
            }
        }
    }
}
