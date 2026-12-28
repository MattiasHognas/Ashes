namespace Ashes.Semantics;

// A counted tuple with an element of an unresolved type standing directly in it (`(k, "q", js)` in
// a loop generic over `k` and `js`) is owned by the loop that rebuilds it, and its type has no
// complete copy, so the function left a request for an arena result unanswered. The caller that
// asks, a generic body applying the function it was handed (`let through g n = g(0)(n)(mk(900))`),
// takes its own reference to what it gets and never releases the one the function answered with:
// the whole argument stayed behind on every call. The tuple's copy and release pass the open word
// as it stands, which is what a scalar's do, so the request is answered with the open elements
// taken for scalars: the arena copy carries the same words, and the counted tuple is released
// without them (GRC_NO_REQUESTEDTUPLEWITHOPENWORD).
public sealed partial class Lowering
{
    // The tuple's type with each open element taken for a scalar; null for a type without one.
    private TypeRef? RequestedTupleWithOpenWords(TypeRef resultType)
        => RuleSwitches.REQUESTEDTUPLEWITHOPENWORD
            && RuleSwitches.OPENTUPLEELEMENTWORD
            && Prune(resultType) is TypeRef.TTuple tuple
            && tuple.Elements.Any(IsOpenTupleWord)
                ? new TypeRef.TTuple([.. tuple.Elements.Select(element => IsOpenTupleWord(element) ? new TypeRef.TInt() : element)])
                : null;

    // A parameter the loop owns as such a tuple is not taken over from a caller that hands its
    // argument on: the caller knows the argument at its own types and owns what the open words
    // refer to, which a release of the tuple here would pass by. The loop takes a reference of its
    // own, and the caller releases the argument.
    private bool LeavesOpenTupleWordsWithTheCaller(TypeRef parameterType)
        => RequestedTupleWithOpenWords(parameterType) is not null;

    private bool IsOpenTupleWord(TypeRef element)
        => Prune(element) is TypeRef.TVar or TypeRef.TTypeParam;
}
