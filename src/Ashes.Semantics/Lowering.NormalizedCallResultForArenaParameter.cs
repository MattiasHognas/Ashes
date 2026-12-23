namespace Ashes.Semantics;

// A self call's successor that is a let around a call whose argument the let owns
// (`loop(i + 1)(let y = part(mk(i)) in rest(y))`): `y` is released behind the body's result, so
// the result is first given a reference of its own, or copied when it is an arena value. That
// owned value then went into a parameter that stays in the arena, which releases nothing: it was
// taken for no call result, so it was not parked and the back edge had no release for it. And the
// reference of `y` handed to `rest`, waiting in its owned slot until the successors hold references
// of their own, was not released on that edge either, because an arena parameter's successor is
// taken to borrow the iteration's values: the next round overwrote the slot. Such a successor is a
// call result like any other for the parking rule, and it owns every part it reaches, so it does
// not keep the iteration's owned slots from being released
// (GRC_NO_NORMALIZEDCALLRESULTFORARENAPARAMETER).
public sealed partial class Lowering
{
    private readonly HashSet<(List<IrInst> Body, int Temp)> _ownedCopiesOfCallResults = [];

    private static bool NormalizedCallResultForArenaParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDCALLRESULTFORARENAPARAMETER") is null;

    // Called where a value was given an owned reference or an owned copy: remembers the result
    // when the value is a call's own result.
    private void NoteOwnedCopyOfCallResult(int sourceTemp, int resultTemp)
    {
        if (DefinitionOf(sourceTemp) is IrInst.CallKnown or IrInst.CallClosure)
        {
            _ = _ownedCopiesOfCallResults.Add((_inst, resultTemp));
        }
    }

    // The owned reference or copy of a call result of this iteration, held by no owned slot. An
    // outer let around the inner one settles it into a slot of its own, read once.
    private bool IsOwnedCopyOfCallResult(int temp)
        => NormalizedCallResultForArenaParameterEnabled
            && GeneralRcEnabled
            && IsSettledOwnedCopyOfCallResult(temp, 0);

    private bool IsSettledOwnedCopyOfCallResult(int temp, int depth)
    {
        if (StoredIntoOwnedSlot(temp))
        {
            return false;
        }

        if (_ownedCopiesOfCallResults.Contains((_inst, temp)))
        {
            return true;
        }

        if (depth >= 4
            || DefinitionOf(temp) is not IrInst.LoadLocal load
            || _generalRcOwnedSlots.Any(owned => owned.Slot == load.Slot))
        {
            return false;
        }

        int settled = -1;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
            {
                if (settled >= 0)
                {
                    return false;
                }

                settled = store.Source;
            }
            else if (instruction is IrInst.LoadLocal other && other.Slot == load.Slot && other.Target != temp)
            {
                return false;
            }
        }

        return settled >= 0 && IsSettledOwnedCopyOfCallResult(settled, depth + 1);
    }
}
