namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ScalarVariantInTupleResultEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SCALARVARIANTINTUPLERESULT") is null;

    // Whether a tuple result can be copied onto the reference-counted heap with every part it holds,
    // and released there. Besides the parts a counted tuple may be built with (CanRuntimeManageOwnedTupleType)
    // these are the variants of scalar fields alone whose constructors differ in arity: `Some(1)` in
    // `(Some(1), ("b" :: ts) :: [])` has no fixed size to copy and no counted child, so neither of the
    // layouts admitted there covers it, though the copy and the release switch on its tag as for any
    // other variant. The tuple stayed in the arena, and nobody released the reference its list took to
    // `ts` (GRC_NO_SCALARVARIANTINTUPLERESULT).
    private bool CanCopyTupleResultWithItsParts(TypeRef.TTuple tuple)
        => CanRuntimeManageOwnedTupleType(tuple)
            || (ScalarVariantInTupleResultEnabled && tuple.Elements.All(IsCopyableTupleResultPart));

    private bool IsCopyableTupleResultPart(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TTuple tuple => tuple.Elements.All(IsCopyableTupleResultPart),
            TypeRef.TList list => IsCopyableTupleResultPart(list.Element),
            TypeRef.TNamedType named when IsRuntimeCopyAdtLayout(named) => true,
            TypeRef pruned => IsRuntimeOwnedTupleElementLayout(pruned, []),
        };
}
