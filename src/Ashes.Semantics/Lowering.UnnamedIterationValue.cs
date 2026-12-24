namespace Ashes.Semantics;

// `go(if c then grow(registry)(i) else registry)(given (k) -> nameOf(context) + ..)`: the arm's call
// result waits in an owned slot of the iteration and the join, handed to a counted parameter, takes a
// reference of its own. The other successor is an arena closure over a record of the same type, so by
// its type it could hold a part of the result, and a value no name was bound to had no names to
// compare either: the slot was left unreleased, one result per iteration. What the closure was built
// from is known, though: a successor whose value flow, read back to the loop's parameters, meets
// neither the slot nor anything its value was made from holds nothing of it. Where the two flows meet
// the value is kept. The parameters end the search because a value this iteration
// made is no part of one, which the slot's freshness flag vouches for at run time
// (GRC_NO_UNNAMEDITERATIONVALUE).
public sealed partial class Lowering
{
    private bool UnnamedValueReachesNoSuccessor(PendingTcoReset info, GeneralRcOwnedSlot owned, bool successorsNormalized)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNNAMEDITERATIONVALUE") is not null
            || !successorsNormalized
            || owned.FreshSlot < 0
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

        if (!SuccessorsAreStillDefined(borrowing))
        {
            return false;
        }

        // The slot may hold a second reference to a value the successor holds under another temp (a
        // let's list put into a cell, the cell's own reference withdrawn), or a value made from one the
        // successor holds a part of: the two are apart only where nothing either was built from is
        // shared.
        HashSet<int> parameters = [.. info.ParamSlots];
        HashSet<int> held = [];
        if (LocalSlotsReachingTemps(borrowing, independentSlots: parameters, visitedTemps: held).Contains(owned.Slot))
        {
            return false;
        }

        HashSet<int> origin = [];
        _ = LocalSlotsReachingTemps(
            _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == owned.Slot).Select(store => store.Source),
            independentSlots: parameters,
            visitedTemps: origin);
        return !origin.Overlaps(held);
    }
}
