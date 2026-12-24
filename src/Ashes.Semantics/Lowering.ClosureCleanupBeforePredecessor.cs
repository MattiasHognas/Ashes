namespace Ashes.Semantics;

// `match b with | Full(xs, f) -> go(doubled(i))(i - 1)`: at the back edge the closure `f` is cleaned
// up, which closes what an arena closure owns and passes over a counted one. Which of the two it is
// stands in the closure itself, and `f` is a part of the parameter `b`: with `b` released first, the
// clean-up read a freed closure, and called whatever stood in the place of its dropper once the cell
// had been used again. Closures a binding only borrows are cleaned up while the parameters still hold
// them (GRC_NO_CLOSURECLEANUPBEFOREPREDECESSOR).
public sealed partial class Lowering
{
    private HashSet<OwnershipInfo> EmitClosureCleanupsBeforePredecessorDrops(PendingTcoReset info, bool[] dropPredecessor)
    {
        HashSet<OwnershipInfo> cleaned = [];
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSURECLEANUPBEFOREPREDECESSOR") is not null
            || !Array.Exists(dropPredecessor, dropped => dropped))
        {
            return cleaned;
        }

        foreach (OwnershipInfo owned in info.IterationOwnedDrops)
        {
            if (IsBorrowedClosureOfTheRound(info, owned) && !CleanedAtThisBackEdge(owned))
            {
                EmitIterationOwnedDropBesideKeepingBackEdge(info, owned);
                _ = cleaned.Add(owned);
            }
        }

        return cleaned;
    }

    private bool IsBorrowedClosureOfTheRound(PendingTcoReset info, OwnershipInfo owned)
        => owned is { RuntimeManaged: false, PerceusPatternOwner: false, PlacedPatternOwnerRelease: null }
            && IsFunctionOwnership(owned)
            && !IsParkedArenaCellRetainOwner(owned)
            && !IsArenaCellRetainOwner(owned)
            && !KeptForHandedOnArenaClosure(info, owned);

    // The closures cleaned up already at the back edge of this number.
    private (int BackEdge, HashSet<OwnershipInfo> Owners) _closuresCleanedAtBackEdge = (-1, new(ReferenceEqualityComparer.Instance));

    private bool CleanedAtThisBackEdge(OwnershipInfo owned)
        => _closuresCleanedAtBackEdge.BackEdge == _generalRcBackEdgeId && _closuresCleanedAtBackEdge.Owners.Contains(owned);

    // `match (wrap(2), mk(2)) with | (a, b) -> loop(i - 1)(acc + byteLength(a(Unit) + b(Unit)))`: a
    // counted closure a call handed over that has no arena copy waits on a list of the loop, and the
    // list's release at the back edge ran ahead of the clean-up of `a`, which then read the freed
    // closure as above (GRC_NO_CLOSURECLEANUPBEFOREPARKEDRELEASE).
    private void CleanClosuresBeforeParkedRelease(PendingTcoReset info, TypeRef parkedType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSURECLEANUPBEFOREPARKEDRELEASE") is not null
            || !TypeMayHoldClosure(parkedType))
        {
            return;
        }

        if (_closuresCleanedAtBackEdge.BackEdge != _generalRcBackEdgeId)
        {
            _closuresCleanedAtBackEdge = (_generalRcBackEdgeId, new HashSet<OwnershipInfo>(ReferenceEqualityComparer.Instance));
        }

        foreach (OwnershipInfo owned in info.IterationOwnedDrops)
        {
            if (IsBorrowedClosureOfTheRound(info, owned) && _closuresCleanedAtBackEdge.Owners.Add(owned))
            {
                EmitIterationOwnedDropBesideKeepingBackEdge(info, owned);
            }
        }
    }
}
