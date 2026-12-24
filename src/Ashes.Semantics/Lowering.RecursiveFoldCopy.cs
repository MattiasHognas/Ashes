namespace Ashes.Semantics;

/// <summary>
/// A fold whose loop also recurses outside its back edge (a tree fold: <c>go(acc)(left)</c> feeds the
/// node's step, then <c>go(step)(right)</c> loops). The element specialization of a function that
/// declined no cons is made only for the accumulator: the generic body cannot release the
/// predecessor accumulator, nor hand a fresh step result to its caller owned. Such a copy is kept
/// even when its body still calls the function outside the loop, because the recursion only threads
/// the accumulator through calls that each own their result; the quadratic hazard the self-reference
/// check guards against is a list producer's per-level result copy, which a fold without declined
/// conses does not make.
/// </summary>
public sealed partial class Lowering
{
    private static bool RecursiveFoldCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RECURSIVEFOLDCOPY") is null;

    // Whether a candidate registered now qualifies only through an accumulator its back edges thread:
    // no cons of its body was declined for an unresolved element.
    private bool IsAccumulatorOnlyCandidate(int declinesBeforeValue)
        => RecursiveFoldCopyEnabled && _abstractElementTmcDeclines == declinesBeforeValue;

    // An accumulator-only copy settles its own types at its call sites (the inner loop's self-call
    // result is still a variable where it is lowered, and only the discovery pass's pin makes it the
    // concrete accumulator type the ownership contract decides from); the generic body's site leaves
    // that type open, so the copy's sites are keyed by the copy, as a type copy's are.
    private static bool ScopesAccumulatorCopyPins(ElementSpecializationCandidate candidate)
        => candidate.AccumulatorOnly && RecursiveFoldCopyEnabled;

    // The suffix a copy's call sites are keyed by. The cache key numbers named types in the order a
    // pass meets them, which differs between the discovery and the emitting pass, so an
    // accumulator-only copy is keyed by the types' names instead: two declarations sharing a name
    // only make their sites conflict, which leaves them unpinned.
    private string PinScopeKey(ElementSpecializationCandidate candidate, IReadOnlyList<TypeRef> parameterTypes, string cacheKey)
        => !candidate.ResultTyped && (candidate.TypeCopy || !ScopesAccumulatorCopyPins(candidate))
            ? cacheKey
            : (candidate.ResultTyped ? OpenResultCopyMark : "") + candidate.Name + "|" + string.Join(",", parameterTypes.Select(PassStableTypeKey));

    private string PassStableTypeKey(TypeRef type) => Prune(type) switch
    {
        TypeRef.TList list => $"List({PassStableTypeKey(list.Element)})",
        TypeRef.TTuple tuple => $"Tuple({string.Join(",", tuple.Elements.Select(PassStableTypeKey))})",
        TypeRef.TFun function => $"Fun({PassStableTypeKey(function.Arg)},{PassStableTypeKey(function.Ret)})",
        TypeRef.TPtr pointer => $"Ptr({PassStableTypeKey(pointer.Pointee)})",
        TypeRef.TNamedType named => $"{named.Symbol.Name}({string.Join(",", named.TypeArgs.Select(PassStableTypeKey))})",
        TypeRef.TVar => "Var",
        TypeRef other => Pretty(other),
    };

    // Whether a finished specialization body is kept: no cons declined, and either no recursion
    // outside the loop or an accumulator-only candidate whose accumulators are all records.
    private bool KeepsElementSpecializationBody(ElementSpecializationCandidate candidate, IReadOnlyList<TypeRef> parameterTypes)
        => candidate.TypeCopy
            || (_elementSpecializationTmcDeclines == 0
                && (_elementSpecializationSelfReferences == 0
                    || (candidate.AccumulatorOnly && RecursiveFoldCopyEnabled && OnlyRecordAccumulators(parameterTypes))));

    // The copy keeps its recursion only for record accumulators (a context of maps and lists): a
    // list or a recursive variant threaded through a recursion outside the loop is left to the
    // generic body, whose copy leaked a map accumulator a constrained folder rebuilt. Function
    // parameters (the folder) are not accumulators.
    private bool OnlyRecordAccumulators(IReadOnlyList<TypeRef> parameterTypes)
    {
        bool any = false;
        foreach (TypeRef parameterType in parameterTypes)
        {
            switch (Prune(parameterType))
            {
                case TypeRef.TFun:
                    continue;
                case TypeRef.TNamedType { Symbol.DeclaringSyntax.IsRecord: true }:
                    any = true;
                    continue;
                default:
                    return false;
            }
        }

        return any;
    }
}
