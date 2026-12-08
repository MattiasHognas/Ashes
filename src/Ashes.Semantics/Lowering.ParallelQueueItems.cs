namespace Ashes.Semantics;

// A queued reduce publishes every mapper and merge result as an item other workers read. An item of
// a contract result type stays where its producer built it, counted in the producer's cells: the
// merges borrow it, and once the parent has copied the merge root out, each producer releases the
// items it holds in its own identity, so no thread writes a count another thread may write.
public sealed partial class Lowering
{
    private static bool QueueItemDropEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_QUEUEITEMDROP") is null;

    // The helper releasing one item of the reduce's result type, or null when the items are copied
    // into their producer's arena (a type outside the contract, or one held in a single cell).
    private string? QueueItemDropperLabel(TypeRef resultType)
        => QueueItemDropEnabled && IsGeneralRcValueType(resultType)
            ? SynthesizeStructuralOwnerDropper(resultType)
            : null;
}
