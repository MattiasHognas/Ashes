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

        _valueStandIns.UnionWith(discovery._valueStandIns);
        foreach (int variable in discovery._dispatchSlotUses)
        {
            if (discovery._neverFixedStandIns.TryGetValue(variable, out TypeRef? standIn))
            {
                _ = _dispatchSlotStandIns.Add(standIn);
            }
        }
    }

    // The type as a reader of the program sees it (a hover, the interactive prompt): every stand-in
    // is the open variable again. GetTypeAtPosition and LastLoweredType hand types out through it; any
    // other reader of inferred types outside code generation must do the same, or it shows Int.
    private TypeRef ShownType(TypeRef type)
    {
        if (_shownVariables.Count == 0)
        {
            return type;
        }

        TypeRef pruned = Prune(type);
        if (_shownVariables.TryGetValue(pruned, out TypeRef? variable))
        {
            return variable;
        }

        return pruned switch
        {
            TypeRef.TList list => new TypeRef.TList(ShownType(list.Element)),
            TypeRef.TTuple tuple => new TypeRef.TTuple([.. tuple.Elements.Select(ShownType)]),
            TypeRef.TNamedType named => new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(ShownType)]),
            TypeRef.TPtr pointer => new TypeRef.TPtr(ShownType(pointer.Pointee)),
            TypeRef.TFun function => new TypeRef.TFun(ShownType(function.Arg), ShownType(function.Ret))
            {
                Row = function.Row is null ? null : ShownType(function.Row),
            },
            TypeRef.TCapability capability => new TypeRef.TCapability(capability.Symbol, [.. capability.Args.Select(ShownType)]),
            TypeRef.TRow row => new TypeRef.TRow(
                [.. row.Capabilities.Select(capability => (TypeRef.TCapability)ShownType(capability))],
                row.Tail is null ? null : ShownType(row.Tail)),
            _ => pruned,
        };
    }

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
        => Environment.GetEnvironmentVariable("GRC_NO_NEVERFIXEDVARIABLEPIN") is null;
}
