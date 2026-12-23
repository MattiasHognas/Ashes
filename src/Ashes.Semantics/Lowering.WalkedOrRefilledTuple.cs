namespace Ashes.Semantics;

/// <summary>
/// A list the loop walks and refills is counted when its elements are texts, numbers, lists of
/// those, records or variants. A list of tuples was not (<c>(b, a) :: (if c then append(xs)(rest)
/// else rest)</c>, a stack of <c>(Int, Val)</c>): it stayed in the arena, where nothing releases
/// what a call built for it. A tuple whose every part the rule takes as an element of its own is
/// one too: a part matched out of a counted list is protected wherever it escapes, whether the
/// pattern goes through a tuple or a constructor (<c>GRC_NO_WALKREFILLTUPLES</c>).
/// </summary>
public sealed partial class Lowering
{
    private bool IsWalkedOrRefilledPart(TypeRef element)
        => IsWalkedOrRefilledElement(element)
            || IsWalkedOrRefilledRecordElement(element)
            || IsWalkedOrRefilledStringVariantElement(element)
            || IsWalkedOrRefilledContractVariantElement(element);

    // A closure is a part when its type is admitted to counted data, a nested tuple when its own
    // parts are. A tuple of numbers alone holds nothing to release.
    private bool IsWalkedOrRefilledTupleElement(TypeRef element)
        => Environment.GetEnvironmentVariable("GRC_NO_WALKREFILLTUPLES") is null
            && element is TypeRef.TTuple tuple
            && !CanArenaReset(tuple)
            && !ContainsUnresolvedLayoutType(tuple, [])
            && tuple.Elements.All(part => IsWalkedOrRefilledPart(Prune(part))
                || Prune(part) is TypeRef.TFun function && IsClosureDataAdmissible(function)
                || IsWalkedOrRefilledTupleElement(Prune(part)))
            && CanRuntimeManageTcoListElement(tuple);
}
