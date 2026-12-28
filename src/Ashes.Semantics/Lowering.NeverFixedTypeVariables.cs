using Ashes.Frontend;

namespace Ashes.Semantics;

// `match drive(n)(Map.empty)([]) with | (m, acc) -> given (k) -> look(k)(m) + length(acc)`, where
// drive conses `[]` onto acc: the element type of those empty lists is settled by nothing in the
// program and generalized by no binding. No value of it exists, but a type still holding the
// variable has no known layout, so the closure over acc could not own its captures, stayed in the
// arena, and the call's map was kept for it. Once the discovery pass has inferred the whole program,
// such a variable of a call's result type is taken to be Int, the emitting pass pinning the site as
// it does one a later use settled (GRC_NO_NEVERFIXEDVARIABLEPIN). The type shown to the user keeps the
// open variable.
public sealed partial class Lowering
{
    private readonly HashSet<int> _quantifiedVariables = [];

    private TypeScheme NoteQuantifiedVariables(TypeScheme scheme)
    {
        if (_collectInferredTraitElaboration)
        {
            if (_generalizingValue)
            {
                _valueQuantifiedVariables.UnionWith(scheme.Quantified.Select(variable => variable.Id));
                NoteFunctionVariablesOfValue(scheme.Body);
            }
            else
            {
                NoteFunctionQuantifiedVariables(scheme);
                NoteUnreadParameterVariables(scheme);
            }

            foreach (TraitConstraint constraint in scheme.Constraints)
            {
                NoteConstrainedVariables(constraint);
            }
        }

        return scheme;
    }

    // A variable a trait goal names is left to the trait's own resolution.
    private void NoteConstrainedVariables(TraitConstraint constraint)
    {
        foreach (TypeRef argument in constraint.TypeArgs)
        {
            FtvType(argument, _quantifiedVariables);
        }
    }

    // The variables some binding generalizes, by the variable each stands for now.
    private HashSet<int> GeneralizedVariables()
    {
        ResolveValueGeneralizedVariables();
        HashSet<int> generalized = [];
        foreach (int variable in _quantifiedVariables)
        {
            FtvType(new TypeRef.TVar(variable), generalized);
        }

        foreach ((string _, TraitConstraint constraint) in _pendingAmbiguousTraitGoals)
        {
            foreach (TypeRef argument in constraint.TypeArgs)
            {
                FtvType(argument, generalized);
            }
        }

        generalized.UnionWith(SettleResultVariables(generalized));
        _functionGeneralizedVariables = generalized;
        SettleDispatchSlotVariables(generalized);
        return generalized;
    }

    // The Int standing for each never-fixed variable, or the type its uses settle on
    // (Lowering.ResultVariableUses.cs), by the discovery pass's variable. One instance per variable,
    // told from every other such type by reference: only code generation takes it for what it is.
    private readonly Dictionary<int, TypeRef> _neverFixedStandIns = [];

    // The open variable a stand-in is shown as, in the pass whose types are shown.
    private readonly Dictionary<TypeRef, TypeRef> _shownVariables = new(ReferenceEqualityComparer.Instance);

    private TypeRef NeverFixedStandIn(int variable)
    {
        if (!_neverFixedStandIns.TryGetValue(variable, out TypeRef? standIn))
        {
            standIn = _typesOfResultVariables.TryGetValue(variable, out TypeRef? used) ? used with { } : new TypeRef.TInt();
            _neverFixedStandIns[variable] = standIn;
            _ = _standIns.Add(standIn);
            NoteValueStandIn(variable, standIn);
        }

        return standIn;
    }

    private void CopyNeverFixedStandIns(Lowering discovery)
    {
        foreach (TypeRef standIn in discovery._neverFixedStandIns.Values)
        {
            _shownVariables[standIn] = NewTypeVar();
        }

        KeepDiscoveredTypes(discovery);
        _valueStandIns.UnionWith(discovery._valueStandIns);
        foreach (int variable in discovery._dispatchSlotUses)
        {
            if (discovery._neverFixedStandIns.TryGetValue(variable, out TypeRef? standIn))
            {
                _ = _dispatchSlotStandIns.Add(standIn);
            }
        }
    }

    // The discovery pass, kept where types are shown: it inferred the program with every variable
    // open, so it tells a part no use settled from one that has the stand-in's type at that place.
    private Lowering? _discoveryOfShownTypes;

    // The type of the whole program as the discovery pass inferred it.
    private TypeRef? _discoveredProgramType;

    private void KeepDiscoveredTypes(Lowering discovery)
    {
        _discoveryOfShownTypes = _shownVariables.Count > 0 && _configuration.CollectHoverTypes ? discovery : null;
        _discoveredProgramType = _shownVariables.Count > 0 && discovery.LastLoweredType is { } type
            ? discovery.PruneConstraintType(type)
            : null;
    }

    private HoverTypeInfo ShownHover(HoverTypeInfo hover, int position)
    {
        TypeRef? discovered = _discoveryOfShownTypes?.NarrowestHoverAt(position) is { } found
            && found.Span.Equals(hover.Span)
            && found.IsDefinition == hover.IsDefinition
            && string.Equals(found.Name, hover.Name, StringComparison.Ordinal)
                ? _discoveryOfShownTypes.PruneConstraintType(found.Type)
                : null;
        return hover with { Type = ShownType(hover.Type, discovered) };
    }

    // The type as a reader of the program sees it (a hover, the interactive prompt): a stand-in is the
    // open variable again, unless the discovery pass settled that part. `let xs = [] in ("a", xs)` read
    // as a `(Str, List(Int))` keeps the stand-in in the binding, and the pair's list is one of Int
    // while the binding's own is of any type. GetTypeAtPosition and LastLoweredType hand types out
    // through it; any other reader of inferred types outside code generation must do the same, or it
    // shows a stand-in where nothing settled the type.
    private TypeRef ShownType(TypeRef type, TypeRef? discovered)
    {
        if (_shownVariables.Count == 0)
        {
            return type;
        }

        TypeRef pruned = Prune(type);
        if (_shownVariables.TryGetValue(pruned, out TypeRef? variable))
        {
            return discovered is null or TypeRef.TVar ? variable : pruned;
        }

        return pruned switch
        {
            TypeRef.TList list => new TypeRef.TList(ShownType(list.Element, (discovered as TypeRef.TList)?.Element)),
            TypeRef.TTuple tuple => new TypeRef.TTuple(ShownTypes(tuple.Elements, (discovered as TypeRef.TTuple)?.Elements)),
            TypeRef.TNamedType named => new TypeRef.TNamedType(
                named.Symbol,
                ShownTypes(named.TypeArgs, (discovered as TypeRef.TNamedType)?.TypeArgs)),
            TypeRef.TPtr pointer => new TypeRef.TPtr(ShownType(pointer.Pointee, (discovered as TypeRef.TPtr)?.Pointee)),
            TypeRef.TFun function => new TypeRef.TFun(
                ShownType(function.Arg, (discovered as TypeRef.TFun)?.Arg),
                ShownType(function.Ret, (discovered as TypeRef.TFun)?.Ret))
            {
                Row = function.Row is null ? null : ShownType(function.Row, null),
            },
            TypeRef.TCapability capability => new TypeRef.TCapability(capability.Symbol, ShownTypes(capability.Args, null)),
            TypeRef.TRow row => new TypeRef.TRow(
                [.. row.Capabilities.Select(capability => (TypeRef.TCapability)ShownType(capability, null))],
                row.Tail is null ? null : ShownType(row.Tail, null)),
            _ => pruned,
        };
    }

    private TypeRef[] ShownTypes(IReadOnlyList<TypeRef> types, IReadOnlyList<TypeRef>? discovered)
        => [.. types.Select((type, index) => ShownType(type, discovered?.Count == types.Count ? discovered[index] : null))];

    private TypeRef FixNeverFixedVariables(TypeRef resolved, HashSet<int> generalized)
        => resolved switch
        {
            TypeRef.TVar variable when !generalized.Contains(variable.Id) => NeverFixedStandIn(variable.Id),
            TypeRef.TList list => new TypeRef.TList(FixNeverFixedVariables(list.Element, generalized)),
            TypeRef.TTuple tuple => new TypeRef.TTuple([.. tuple.Elements.Select(element => FixNeverFixedVariables(element, generalized))]),
            TypeRef.TNamedType named => new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(argument => FixNeverFixedVariables(argument, generalized))]),
            _ => resolved,
        };

    private static bool NeverFixedVariablePinEnabled
        => RuleSwitches.NEVERFIXEDVARIABLEPIN;
}
