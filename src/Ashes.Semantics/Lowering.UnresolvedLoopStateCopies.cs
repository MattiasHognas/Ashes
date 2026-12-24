namespace Ashes.Semantics;

// `let recursive loop i n st = if i == n then .. else loop(i + 1)(n)(match st with | (s, _) -> (s, []))`:
// the loop never says what the list of its state holds, so it is generic in the element, and the
// parameter's type has no known layout: a round's counted pair is handed on and nobody releases it.
// Where the function's result names no such variable the function was compiled once, for every type.
// It is copied per concrete instantiation at its saturating calls, as one passing a call's result of
// variable type on is (Lowering.AbstractCallResultArgumentCopies.cs): in the copy the state is
// counted and released round by round (GRC_NO_UNRESOLVEDLOOPSTATECOPIES). Only a tuple or a value of
// a declared type is such a state, and only one some round replaces.
public sealed partial class Lowering
{
    private static bool UnresolvedLoopStateCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNRESOLVEDLOOPSTATECOPIES") is null;

    private void NoteUnresolvedLoopStates(TypeRef[] argumentTypes, bool[] passThrough)
    {
        if (!AbstractCallResultArgumentCopiesEnabled || !UnresolvedLoopStateCopiesEnabled || _elementSpecializationDepth != 0)
        {
            return;
        }

        for (int index = 0; index < argumentTypes.Length; index++)
        {
            if (index < passThrough.Length && !passThrough[index] && IsUnresolvedLoopState(argumentTypes[index]))
            {
                _abstractCallResultArguments.Add(argumentTypes[index]);
            }
        }
    }

    private bool IsUnresolvedLoopState(TypeRef type)
        => Prune(type) is TypeRef.TTuple or TypeRef.TNamedType && ContainsUnresolvedLayoutType(Prune(type), []);

    // Whether each variable of the result a parameter does not carry is one no value can have.
    private bool ResultVariablesSettleWithParameters(TypeRef result, HashSet<int> resultVariables, HashSet<int> parameterVariables)
    {
        if (resultVariables.IsSubsetOf(parameterVariables))
        {
            return true;
        }

        return FunctionResultVariablePinEnabled
            && UnresolvedLoopStateCopiesEnabled
            && Prune(result) is TypeRef.TTuple or TypeRef.TList or TypeRef.TNamedType;
    }
}
