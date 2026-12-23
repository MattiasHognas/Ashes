using Ashes.Frontend;

namespace Ashes.Semantics;

// `match drive(n)(Map.empty)([]) with | (m, acc) -> given (k) -> look(k)(m) + length(acc)`, where
// drive conses `[]` onto acc: the element type of those empty lists is settled by nothing in the
// program and generalized by no binding. No value of it exists, but a type still holding the
// variable has no known layout, so the closure over acc could not own its captures, stayed in the
// arena, and the call's map was kept for it. Once the discovery pass has inferred the whole program,
// such a variable of a call's result type is taken to be Int, the emitting pass pinning the site as
// it does one a later use settled (GRC_NO_NEVERFIXEDVARIABLEPIN).
public sealed partial class Lowering
{
    private readonly HashSet<int> _quantifiedVariables = [];

    private TypeScheme NoteQuantifiedVariables(TypeScheme scheme)
    {
        if (_collectInferredTraitElaboration)
        {
            foreach (TypeVar variable in scheme.Quantified)
            {
                _quantifiedVariables.Add(variable.Id);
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

        return generalized;
    }

    private static TypeRef FixNeverFixedVariables(TypeRef resolved, HashSet<int> generalized)
        => resolved switch
        {
            TypeRef.TVar variable when !generalized.Contains(variable.Id) => new TypeRef.TInt(),
            TypeRef.TList list => new TypeRef.TList(FixNeverFixedVariables(list.Element, generalized)),
            TypeRef.TTuple tuple => new TypeRef.TTuple([.. tuple.Elements.Select(element => FixNeverFixedVariables(element, generalized))]),
            TypeRef.TNamedType named => new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(argument => FixNeverFixedVariables(argument, generalized))]),
            _ => resolved,
        };

    private static bool NeverFixedVariablePinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_NEVERFIXEDVARIABLEPIN") is null;
}
