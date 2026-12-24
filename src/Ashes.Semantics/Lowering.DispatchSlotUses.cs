using Ashes.Frontend;

namespace Ashes.Semantics;

// `ping i n st = if i == n then st else let a = (i, tx(i), []) in pong(i + 1)(n)(a) and pong ..`:
// the members never say what the list of their state holds, so the group is generic in the element
// and the dispatch loop's state has no known layout: a round's counted tuple was left in the arena
// state's place and released by nobody. A loop of one function is copied per concrete type
// (Lowering.UnresolvedLoopStateCopies.cs); a dispatch loop is not, since a copy without the loop
// would grow the stack. Where every use of the group in the program takes the variable at one type
// of plain data, the loop is lowered at that type (GRC_NO_DISPATCHSLOTUSES). The type shown keeps the
// open variable.
public sealed partial class Lowering
{
    private const int DispatchSlotSiteCount = -6;

    private static bool DispatchSlotUsesEnabled
        => FunctionResultVariablePinEnabled && DispatchLoopParametersEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_DISPATCHSLOTUSES") is null;

    private readonly List<(string Key, IReadOnlyList<TypeRef> Types)> _pendingDispatchSlotTypes = [];

    private readonly Dictionary<string, List<TypeRef>> _provenDispatchSlotTypes = new(StringComparer.Ordinal);

    private void RecordOrPinDispatchSlotTypes(RecursiveGroupExpr group, IReadOnlyList<TypeRef> slotTypes)
    {
        if (!DispatchSlotUsesEnabled
            || !slotTypes.Any(ContainsUnsettledVariable)
            || CallResultTypeKey(group.Bindings[0].Value, DispatchSlotSiteCount) is not { } key)
        {
            return;
        }

        if (_collectInferredTraitElaboration)
        {
            _pendingDispatchSlotTypes.Add((key, slotTypes));
        }
        else if (!_takesNoStandIns
            && _provenDispatchSlotTypes.TryGetValue(key, out List<TypeRef>? proven)
            && proven.Count == slotTypes.Count)
        {
            _ = _sitesTakingStandIns.Add(key);
            for (int slot = 0; slot < proven.Count; slot++)
            {
                PinSettledParts(slotTypes[slot], proven[slot]);
            }
        }
    }

    // The slot types with each variable the group's uses settle replaced by its type. A group lowered
    // more than once keeps its variables.
    private Dictionary<string, List<TypeRef>> ResolveProvenDispatchSlotTypes()
    {
        Dictionary<string, List<TypeRef>> proven = new(StringComparer.Ordinal);
        Dictionary<int, TypeRef> uses = _dispatchSlotUses.ToDictionary(variable => variable, NeverFixedStandIn);
        foreach (IGrouping<string, (string Key, IReadOnlyList<TypeRef> Types)> site in _pendingDispatchSlotTypes.GroupBy(pending => pending.Key, StringComparer.Ordinal))
        {
            if (site.Count() == 1)
            {
                proven[site.Key] = [.. site.First().Types.Select(type => WithSingleUses(PruneConstraintType(type), uses))];
            }
        }

        return proven;
    }

    // The slots' variables one type serves, in the discovery pass.
    private readonly List<int> _dispatchSlotUses = [];

    // Settles the slots' variables before the call sites are resolved: a use that is a variable
    // nothing settles (an empty list handed to the group) is a use at the type of the others, and its
    // site has to take that type too.
    private void SettleDispatchSlotVariables(HashSet<int> generalized)
    {
        _dispatchSlotUses.Clear();
        HashSet<int> variables = [];
        foreach ((string _, IReadOnlyList<TypeRef> types) in _pendingDispatchSlotTypes)
        {
            foreach (TypeRef type in types)
            {
                FtvType(type, variables);
            }
        }

        if (variables.Count == 0)
        {
            return;
        }

        HashSet<int> constrained = [];
        foreach ((string _, TraitConstraint constraint) in _pendingAmbiguousTraitGoals)
        {
            foreach (TypeRef argument in constraint.TypeArgs)
            {
                FtvType(argument, constrained);
            }
        }

        Dictionary<int, TypeRef?> uses = [];
        List<(int Variable, int Use)> openUses = [];
        foreach ((int quantified, TypeRef instance) in _quantifiedInstantiations)
        {
            if (Prune(new TypeRef.TVar(quantified)) is not TypeRef.TVar { Id: var variable }
                || !variables.Contains(variable)
                || constrained.Contains(variable))
            {
                continue;
            }

            TypeRef resolved = PruneConstraintType(instance);
            if (resolved is TypeRef.TVar { Id: var use } && !generalized.Contains(use) && !_valueGeneralizedVariables.Contains(use))
            {
                openUses.Add((variable, use));
                continue;
            }

            TypeRef? type = IsTypeOfPlainData(resolved) ? resolved : null;
            uses[variable] = uses.TryGetValue(variable, out TypeRef? earlier) ? CommonUse(earlier, type, onlyListElement: false) : type;
        }

        NoteDispatchSlotUses(uses, openUses);
    }

    private void NoteDispatchSlotUses(Dictionary<int, TypeRef?> uses, List<(int Variable, int Use)> openUses)
    {
        // A use another function's variable is tied to at another type leaves the group open.
        foreach ((int variable, int use) in openUses)
        {
            if (uses.TryGetValue(variable, out TypeRef? type)
                && type is not null
                && _typesOfResultVariables.TryGetValue(use, out TypeRef? other)
                && !TypesStructurallyEqual(type, other))
            {
                uses[variable] = null;
            }
        }

        foreach ((int variable, TypeRef? type) in uses)
        {
            if (type is not null)
            {
                _typesOfResultVariables[variable] = type;
                _dispatchSlotUses.Add(variable);
            }
        }

        foreach ((int variable, int use) in openUses)
        {
            if (uses.GetValueOrDefault(variable) is { } type)
            {
                _typesOfResultVariables[use] = type;
            }
        }
    }

    private static TypeRef WithSingleUses(TypeRef type, Dictionary<int, TypeRef> uses)
        => type switch
        {
            TypeRef.TVar variable => uses.GetValueOrDefault(variable.Id, type),
            TypeRef.TList list => new TypeRef.TList(WithSingleUses(list.Element, uses)),
            TypeRef.TTuple tuple => new TypeRef.TTuple([.. tuple.Elements.Select(element => WithSingleUses(element, uses))]),
            TypeRef.TNamedType named => new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(argument => WithSingleUses(argument, uses))]),
            _ => type,
        };
}
