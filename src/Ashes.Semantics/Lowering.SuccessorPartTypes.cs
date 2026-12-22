using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool SuccessorPartTypesRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORPARTTYPES") is null;

    // Takes out of a loop's parameter parts the names that cannot hold a part of an earlier
    // iteration's value by their type (`acc` in `match state with | (m, acc) -> loop(i - 1)((insert(i)(m),
    // i :: acc))`, where the value is the tree `insert` returned): a successor naming such a part
    // bare holds nothing of that value. A name counts only when the loop's body binds it once and
    // the back edge's scope gives its type, so the name the successor reads is that binding.
    private void RemovePartsOfOtherTypes(HashSet<string> parameterParts, PendingTcoReset info, GeneralRcOwnedSlot predecessor)
    {
        if (!SuccessorPartTypesRuleEnabled
            || info.Tco.Body is not { } body
            || SuccessorPartTypesOf(predecessor.Type) is not { } parts
            || !_backEdgeScopes.TryGetValue(_generalRcBackEdgeId, out System.Collections.Immutable.ImmutableSortedDictionary<string, Binding>? scope))
        {
            return;
        }

        Dictionary<string, int> bindings = new(StringComparer.Ordinal);
        foreach (string parameter in info.Tco.ParamNames)
        {
            bindings[parameter] = bindings.GetValueOrDefault(parameter) + 1;
        }

        CountBindings(body, bindings);
        Dictionary<string, int> successorBindings = SuccessorBindings(info);
        parameterParts.RemoveWhere(name =>
            (bindings.GetValueOrDefault(name) == 1 || (SuccessorScopeTypesRuleEnabled && !successorBindings.ContainsKey(name)))
            && scope.TryGetValue(name, out Binding? binding)
            && parts.TrueForAll(part => !CallResultMayContainArgumentType(binding.Type, part, new HashSet<string>(StringComparer.Ordinal))));
    }

    private static bool SuccessorScopeTypesRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORSCOPETYPES") is null;

    // The names the back edge's successor expressions bind themselves. A name bound elsewhere in
    // the body as well (`acc` of an exit arm `(_m, acc) -> acc` beside the arm that loops) is read
    // by the successors through the binding in the back edge's scope unless a successor rebinds it,
    // so that binding's type is the type of what they name (GRC_NO_SUCCESSORSCOPETYPES).
    private Dictionary<string, int> SuccessorBindings(PendingTcoReset info)
    {
        Dictionary<string, int> bindings = new(StringComparer.Ordinal);
        foreach (Expr argument in info.ArgExpressions)
        {
            CountBindings(argument, bindings);
        }

        return bindings;
    }

    // The part types a name must be unable to hold: a string inside the earlier value is retained
    // wherever it is kept, so a name holding strings (the walked list `xs` and its head `x` beside
    // a tree of strings) keeps each alive by itself.
    private List<TypeRef>? SuccessorPartTypesOf(TypeRef predecessorType)
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORSTRINGPARTS") is null
            ? PredecessorPartTypes(predecessorType)
            : HeapPartTypes(predecessorType);
}
