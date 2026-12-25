namespace Ashes.Semantics;

// The owners of a turn in the loop of an async helper were left to the release at the end of their
// scope, which lifetime placement moves in front of the back edge. It moves a release that is one
// instruction on the owner's slot. The release of a counted record, tuple or list walks the value's
// parts, and that of an arena cell's let gives back the references the cell took: neither moves, both
// stood behind the jump, and the value was released by nobody (`let job = Job(work = i, title = text)
// in loop(i - 1)(text + "+")(sum + job.work)`). The back edge releases them, as an ordinary loop's
// does (GRC_NO_SUSPENDINGLOOPTURNGRAPH).
//
// A loop saves every local across its await, and the frame's dropper releases the words that hold
// owned values: the slot of such a value is cleared behind its release.
public sealed partial class Lowering
{
    private static bool SuspendingLoopTurnGraphEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUSPENDINGLOOPTURNGRAPH") is null;

    // The zeros stored behind such a release, by function: no owner's value.
    private readonly Dictionary<object, HashSet<int>> _turnGraphClears = NewFunctionTempNotes();

    private readonly HashSet<OwnershipInfo> _turnGraphOwners = new(ReferenceEqualityComparer.Instance);

    private bool IsReleasedPartByPart(OwnershipInfo info)
        => info is { RuntimeManaged: true, PerceusPatternOwner: false, PlacedPatternOwnerRelease: null, Type: { } type }
            && Prune(type) switch
            {
                TypeRef.TList or TypeRef.TTuple => true,
                TypeRef.TNamedType named => HasRuntimeManagedChildFields(named),
                _ => false,
            };

    // Whether the back edge of a coroutine's loop leaves the owner to the release at its scope's end.
    private bool IsReleasedAtScopeEndOfTurn(OwnershipInfo info)
    {
        if (info.ResultMayViewValue)
        {
            return false;
        }

        if (!SuspendingLoopTurnGraphEnabled)
        {
            return true;
        }

        if (IsReleasedPartByPart(info))
        {
            _ = _turnGraphOwners.Add(info);
            return false;
        }

        return !IsArenaCellRetainOwner(info);
    }

    private void ClearSlotOfReleasedTurnGraph(OwnershipInfo info)
    {
        if (_turnGraphOwners.Contains(info)
            || (SuspendingLoopTurnGraphEnabled && _tcoCtx is { CoroutineLoopFollowsContract: true } && IsReleasedPartByPart(info)))
        {
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(info.Slot, zeroTemp));
            NoteFunctionTemp(_turnGraphClears, zeroTemp);
        }
    }
}
