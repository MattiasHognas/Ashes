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
            if (owned is { RuntimeManaged: false, PerceusPatternOwner: false, PlacedPatternOwnerRelease: null }
                && IsFunctionOwnership(owned)
                && !IsParkedArenaCellRetainOwner(owned)
                && !IsArenaCellRetainOwner(owned)
                && !KeptForHandedOnArenaClosure(info, owned))
            {
                EmitIterationOwnedDropBesideKeepingBackEdge(info, owned);
                _ = cleaned.Add(owned);
            }
        }

        return cleaned;
    }
}
