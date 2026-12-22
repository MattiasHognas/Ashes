using Ashes.Frontend;

namespace Ashes.Semantics;

// The constraints of a scheme come in an order the two passes need not share: the discovery pass
// orders an inferred binding's by the variables its body met first, the emitting pass by those its
// elaborated annotation writes first (`hasEntry category operation operand entries`, whose pattern
// meets the operand before the operation). A type recorded for a read's second constraint is not
// the emitting pass's second constraint's, so a read's types are told apart by where their
// variables stand in the read's own type, which both passes instantiate alike.
public sealed partial class Lowering
{
    // Discovery pass: the type each evidence site was read or called at.
    private readonly List<(string Key, TypeRef Body)> _pendingEvidenceSiteTypes = [];

    // Emitting pass: those types, as the discovery pass left them.
    private readonly Dictionary<string, TypeRef> _discoveredEvidenceSiteTypes = new(StringComparer.Ordinal);

    private void CopyDiscoveredEvidenceSiteTypes(Lowering discovery)
    {
        foreach ((string key, TypeRef body) in discovery._pendingEvidenceSiteTypes)
        {
            _discoveredEvidenceSiteTypes[key] = discovery.PruneConstraintType(body);
        }
    }

    // The discovery pass's type for every argument of the constraints still open here, in their
    // order; null for one that is settled or that the site's type does not name.
    private List<TypeRef?>? AlignedDiscoveredEvidenceTypes(string siteKey, IReadOnlyList<TraitConstraint> constraints, TypeRef body)
    {
        if (!_discoveredAbstractEvidenceTypes.ContainsKey(siteKey)
            || !_discoveredEvidenceSiteTypes.TryGetValue(siteKey, out TypeRef? discovered))
        {
            return null;
        }

        Dictionary<int, TypeRef> byVariable = [];
        AlignEvidenceSiteType(body, discovered, byVariable);
        return [.. constraints.SelectMany(constraint => constraint.TypeArgs)
            .Select(argument => Prune(argument) is TypeRef.TVar open ? byVariable.GetValueOrDefault(open.Id) : null)];
    }

    // The discovery pass's variables are numbered apart from this pass's: only its side is pruned.
    private void AlignEvidenceSiteType(TypeRef here, TypeRef discovered, Dictionary<int, TypeRef> byVariable)
    {
        switch (Prune(here), discovered)
        {
            case (TypeRef.TVar open, _):
                _ = byVariable.TryAdd(open.Id, discovered);
                break;
            case (TypeRef.TFun function, TypeRef.TFun other):
                AlignEvidenceSiteType(function.Arg, other.Arg, byVariable);
                AlignEvidenceSiteType(function.Ret, other.Ret, byVariable);
                break;
            case (TypeRef.TList list, TypeRef.TList other):
                AlignEvidenceSiteType(list.Element, other.Element, byVariable);
                break;
            case (TypeRef.TPtr pointer, TypeRef.TPtr other):
                AlignEvidenceSiteType(pointer.Pointee, other.Pointee, byVariable);
                break;
            case (TypeRef.TTuple tuple, TypeRef.TTuple other) when tuple.Elements.Count == other.Elements.Count:
                AlignEvidenceSiteTypes(tuple.Elements, other.Elements, byVariable);
                break;
            case (TypeRef.TNamedType named, TypeRef.TNamedType other)
                when string.Equals(named.Symbol.Name, other.Symbol.Name, StringComparison.Ordinal) && named.TypeArgs.Count == other.TypeArgs.Count:
                AlignEvidenceSiteTypes(named.TypeArgs, other.TypeArgs, byVariable);
                break;
        }
    }

    private void AlignEvidenceSiteTypes(IReadOnlyList<TypeRef> here, IReadOnlyList<TypeRef> discovered, Dictionary<int, TypeRef> byVariable)
    {
        for (int index = 0; index < here.Count; index++)
        {
            AlignEvidenceSiteType(here[index], discovered[index], byVariable);
        }
    }
}
