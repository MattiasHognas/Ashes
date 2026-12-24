namespace Ashes.Semantics;

// A list of lists of closures (`List(List(Unit -> Str))`). Its elements are lists the element-wise
// deep copy rebuilds, each closure retained or copied through its environment normalizer, as soon
// as the closures' type is admitted to reference-counted data. Refused for the function inside, a
// call's result of such a type had no hand-over: a recursion consing each round's list onto its own
// call's result (`let more = loop(i + 1)(n)(r) in st :: more`) answered an arena spine and kept the
// round's list behind it for good (GRC_NO_NESTEDCLOSURELISTRESULT). A plain list of closures keeps
// the rules of its own.
public sealed partial class Lowering
{
    private bool IsCopiedClosureListElement(TypeRef element)
        => Prune(element) is TypeRef.TFun function
            && Environment.GetEnvironmentVariable("GRC_NO_NESTEDCLOSURELISTRESULT") is null
            && ClosureListHeadRuleEnabled
            && !ContainsUnresolvedLayoutType(function, [])
            && IsClosureDataAdmissible(function);
}
