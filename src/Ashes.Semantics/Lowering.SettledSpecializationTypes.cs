using Ashes.Frontend;

namespace Ashes.Semantics;

// The parameter types of a generic function at a call the discovery pass met with every type known.
// The emitting pass can meet the same call with one still open: in `usePair(pairUp(make)(g))` it
// decides whether to call pairUp's copy at these types once `make` is lowered, before `g` is. The
// types were kept only of calls that were open in the discovery pass too, so this one had none to
// pin, called the generic body, and a counted constructor holding a closure that `make` returned
// there was released by nothing. A call whose types the other pins speak of is left to them
// (GRC_NO_SETTLEDSPECIALIZATIONTYPES).
public sealed partial class Lowering
{
    private readonly List<(string Key, List<TypeRef> Types)> _settledSpecializationTypes = [];

    private void RecordSettledSpecializationTypes(Expr rootExpression, List<TypeRef> parameterTypes)
    {
        if (_collectInferredTraitElaboration
            && Environment.GetEnvironmentVariable("GRC_NO_SETTLEDSPECIALIZATIONTYPES") is null
            && CallResultTypeKey(rootExpression, parameterTypes.Count) is { } key)
        {
            _settledSpecializationTypes.Add((key, parameterTypes));
        }
    }

    // A call met at two different types has none to pin.
    private void AddSettledSpecializationTypes(Dictionary<string, List<TypeRef>> proven)
    {
        HashSet<string> spokenFor = [.. proven.Keys];
        foreach (IGrouping<string, List<TypeRef>> call in _settledSpecializationTypes.GroupBy(entry => entry.Key, entry => entry.Types, StringComparer.Ordinal))
        {
            List<List<TypeRef>> resolved = [.. call.Select(types => types.Select(PruneConstraintType).ToList())];
            if (!spokenFor.Contains(call.Key)
                && resolved.TrueForAll(types => types.Zip(resolved[0]).All(pair => TypesStructurallyEqual(pair.First, pair.Second))))
            {
                proven[call.Key] = resolved[0];
            }
        }
    }
}
