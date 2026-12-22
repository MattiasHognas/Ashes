namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A call result that is a tuple holding closures of admitted function types (a generic `swap`
    // returning the closures of a counted tuple it took apart): the callee's header says whether it
    // built the tuple on the reference-counted heap, and an arena tuple is copied into a counted one
    // (a counted closure retained, an arena one copied through its environment normalizer). Left in
    // the arena, the tuple held the closures with no reference of its own, the consumed argument
    // gave up only its header and nobody released the closures (GRC_NO_CLOSURETUPLECALLRESULT).
    private bool IsCountedClosureTupleCallResult(TypeRef resultType)
        => ClosureTupleCallResultEnabled
            && GeneralRcEnabled
            && Prune(resultType) is TypeRef.TTuple tuple
            && TupleHoldsClosure(tuple)
            && !ContainsUnresolvedLayoutType(tuple, [])
            && CanRuntimeManageOwnedTupleType(tuple)
            && tuple.Elements.All(element => Prune(element) is TypeRef.TFun || CanEmitRuntimeManagedListElementDeepCopy(element));

    private static bool ClosureTupleCallResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURETUPLECALLRESULT") is null;
}
