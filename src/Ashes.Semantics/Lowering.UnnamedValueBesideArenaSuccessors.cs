namespace Ashes.Semantics;

// `let size = weight(Jobs(churn(k)([]))) in loop(i + 1)(n)(Name(Ashes.Text.fromInt(size)) :: acc)`: the
// fresh list waits in an owned slot of the iteration, and the accumulator stays in the arena, a
// list of cells that could hold a list of texts by its type. Such a back edge normalizes no
// successor, and the value flow that tells a successor holding the value from one holding nothing
// of it (Lowering.UnnamedIterationValue.cs) was asked only on an edge that does: the slot was
// stored again unreleased, one list a turn. The same flow decides here, with every successor that
// is no inline value and no parameter handed on taken for one that borrows: none owns a reference
// on such an edge. A number the list was only measured for carries no pointer, so the flow ends
// there (GRC_NO_UNNAMEDVALUEBESIDEARENASUCCESSORS).
public sealed partial class Lowering
{
    private bool UnnamedValueReachesNoArenaSuccessor(PendingTcoReset info, GeneralRcOwnedSlot owned, bool successorsNormalized)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNNAMEDVALUEBESIDEARENASUCCESSORS") is not null
            || successorsNormalized
            || owned.FreshSlot < 0
            || owned.Binders is { Count: > 0 }
            || Prune(owned.Type) is TypeRef.TFun)
        {
            return false;
        }

        List<int> borrowing = [];
        for (int index = 0; index < info.ArgTypes.Length; index++)
        {
            if (!CanArenaReset(Prune(info.ArgTypes[index])) && !info.PassThrough[index])
            {
                borrowing.Add(info.ArgTemps[index]);
            }
        }

        if (!SuccessorsAreStillDefined(borrowing))
        {
            return false;
        }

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
        return origin.Count > 0 && !origin.Overlaps(held);
    }

    // Whether every successor the back edge was recorded with is still a value of the function. A
    // call's copy taken out once its result's type is settled leaves the call's own result in its
    // place, under another temp than the recorded one: the flow read back from the recorded one is
    // empty, which was taken for a proof that the successor holds nothing of the round, and the
    // value it is was released (`older(i - 1)(failed(i))(last)`,
    // GRC_NO_REPLACEDSUCCESSORHOLDSVALUE).
    private bool SuccessorsAreStillDefined(List<int> successors)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_REPLACEDSUCCESSORHOLDSVALUE") is not null)
        {
            return true;
        }

        HashSet<int> undefined = [.. successors];
        foreach (IrInst instruction in _inst)
        {
            undefined.ExceptWith(StateMachineTransform.GetDefinedTemps(instruction));
        }

        return undefined.Count == 0;
    }
}
