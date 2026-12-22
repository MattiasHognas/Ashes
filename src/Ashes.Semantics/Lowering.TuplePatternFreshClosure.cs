using Ashes.Frontend;

namespace Ashes.Semantics;

// A successor read out of a let-bound tuple literal by a match pattern
// (`let p = (probe, i) in match p with | (h, n) -> drive(..)(h)(i - 1)`, probe a closure literal of
// the iteration) is the literal's element: the closure built in this iteration, not the parameter.
// The edge rebuilds the position as a fresh closure, as when the element is named directly, so the
// slot is counted and the successor is copied onto the reference-counted heap with every capture
// (GRC_NO_TUPLEPATTERNFRESHCLOSURE).
public sealed partial class Lowering
{
    private static bool TuplePatternFreshClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLEPATTERNFRESHCLOSURE") is null;

    // Within the arm, the arm's binders no longer name the outer arm's elements; a binder of a tuple
    // pattern over a let-bound tuple literal of as many elements names the literal's element.
    private static IReadOnlyDictionary<string, Expr> EnterTuplePatternElements(
        TcoParamFactsState state,
        Expr scrutinee,
        Pattern pattern,
        HashSet<string> binders,
        IReadOnlyDictionary<string, Expr> letValues)
    {
        IReadOnlyDictionary<string, Expr> outer = state.TuplePatternElementValues;
        if (!TuplePatternFreshClosureRuleEnabled)
        {
            return outer;
        }

        var inner = new Dictionary<string, Expr>(StringComparer.Ordinal);
        foreach ((string name, Expr value) in outer)
        {
            if (!binders.Contains(name))
            {
                inner[name] = value;
            }
        }

        if (scrutinee is Expr.Var source
            && letValues.TryGetValue(source.Name, out Expr? bound)
            && bound is Expr.TupleLit literal
            && pattern is Pattern.Tuple tuple
            && tuple.Elements.Count == literal.Elements.Count)
        {
            for (int index = 0; index < tuple.Elements.Count; index++)
            {
                if (tuple.Elements[index] is Pattern.Var element)
                {
                    inner[element.Name] = literal.Elements[index];
                }
            }
        }

        state.TuplePatternElementValues = inner;
        return outer;
    }

    // The value a self-call argument names when it is such a binder, followed through let aliases;
    // any other argument as it is.
    private static Expr TuplePatternElementValue(
        TcoParamFactsState state,
        Expr structural,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyDictionary<string, int> tailOwners,
        IReadOnlyDictionary<string, Expr> letValues)
        => TuplePatternFreshClosureRuleEnabled
            && structural is Expr.Var name
            && !parameterScope.ContainsKey(name.Name)
            && !tailOwners.ContainsKey(name.Name)
            && !letValues.ContainsKey(name.Name)
            && state.TuplePatternElementValues.TryGetValue(name.Name, out Expr? element)
                ? ResolveLetAliasChain(element, parameterScope, tailOwners, letValues)
                : structural;
}
