namespace Ashes.Semantics;

// A loop owns a tuple with an element of an unresolved type by passing that word on as it stands:
// the tuple's copy does not retain it and its release passes it by, so what the word refers to
// stays with the caller, who knows its type. A pattern binding such a word out of the loop's
// parameter (`match st with | (k, s, js) -> (k, "q", js)`, `k` and `js` open) was given a
// protective owner like a part of known type, and the tuple rebuilt from it kept the retain: one
// reference to the caller's value a round, released by nobody. Such a binding is borrowed
// (GRC_NO_OPENTUPLEWORDBINDINGBORROWED).
public sealed partial class Lowering
{
    private bool BindsOpenWordOfOwnedTuple(PatternBindingPlacementSite site, TcoContext tco)
        => RuleSwitches.OPENTUPLEWORDBINDINGBORROWED
            && RuleSwitches.OPENTUPLEELEMENTWORD
            && IsOpenTupleWord(site.Type)
            && tco.IsRuntimeManagedSlot(site.RootParameterSlot)
            && Prune(tco.GetRuntimeManagedType(site.RootParameterSlot)) is TypeRef.TTuple tuple
            && tuple.Elements.Any(IsOpenTupleWord);
}
