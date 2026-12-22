namespace Ashes.Semantics;

/// <summary>
/// A tuple result holding a tuple (`((xs, acc), 1)`) is owned before a consumed argument is
/// released, as a flat one is: the copy copies the inner tuple element by element and retains each
/// reference-counted element it keeps. Without it the argument was released spine-only, since
/// the arena result might name its heads, and every head the result did not keep (a walked list's
/// strings, copied into the result or dropped) was left behind.
/// </summary>
public sealed partial class Lowering
{
    private static bool NestedTupleOwnResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDTUPLEOWNRESULT") is null;

    // A tuple element that is itself a tuple of elements the owning copy can own.
    private bool IsOwnableNestedResultTuple(TypeRef element)
        => NestedTupleOwnResultEnabled
            && Prune(element) is TypeRef.TTuple inner
            && inner.Elements.All(IsOwnableResultTupleElement);
}
