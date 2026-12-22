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
            || HeapPartTypes(predecessor.Type) is not { } parts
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
        parameterParts.RemoveWhere(name =>
            bindings.GetValueOrDefault(name) == 1
            && scope.TryGetValue(name, out Binding? binding)
            && parts.TrueForAll(part => !CallResultMayContainArgumentType(binding.Type, part, new HashSet<string>(StringComparer.Ordinal))));
    }
}
