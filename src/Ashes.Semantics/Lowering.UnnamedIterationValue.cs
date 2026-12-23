namespace Ashes.Semantics;

// `go(if c then grow(registry)(i) else registry)(given (k) -> nameOf(context) + ..)`: the arm's call
// result waits in an owned slot of the iteration and the join, handed to a counted parameter, takes a
// reference of its own. The other successor is an arena closure over a record of the same type, so by
// its type it could hold a part of the result, and a value no name was bound to had no names to
// compare either: the slot was left unreleased, one result per iteration. What the closure was built
// from is known, though: a successor whose value flow, read back to the loop's parameters, never
// meets the slot holds nothing of it. The parameters end the search because a value this iteration
// made is no part of one, which the slot's freshness flag vouches for at run time
// (GRC_NO_UNNAMEDITERATIONVALUE). The reference kept beside a let-bound cell for the value the cell
// reads (`let w = Jobs(names) in loop(names)(w :: acc)`) is not judged here: the cell reads the
// value through its name, so no flow meets the slot even while a successor holds the cell.
public sealed partial class Lowering
{
    private bool UnnamedValueReachesNoSuccessor(PendingTcoReset info, GeneralRcOwnedSlot owned, bool successorsNormalized)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNNAMEDITERATIONVALUE") is not null
            || !successorsNormalized
            || owned.FreshSlot < 0
            || owned.AliasTemp >= 0
            || owned.Binders is { Count: > 0 }
            || Prune(owned.Type) is TypeRef.TFun)
        {
            return false;
        }

        List<int> borrowing = [];
        for (int index = 0; index < info.ArgTypes.Length; index++)
        {
            if (!CanArenaReset(Prune(info.ArgTypes[index]))
                && !info.PassThrough[index]
                && info.ParamPlacements[index]?.Representation != TcoPlacementRepresentation.RuntimeRc)
            {
                borrowing.Add(info.ArgTemps[index]);
            }
        }

        return !LocalSlotsReachingTemps(borrowing, independentSlots: [.. info.ParamSlots]).Contains(owned.Slot);
    }
}
