using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A generic function whose own result settles without its parameters' type variables (a
    // `cases -> Maybe(Unit -> Str)`) was no type copy candidate, so a call it makes to a type copy
    // candidate at its own parameters' variables (`expandCases(cases)`) stayed in the shared body,
    // where the callee's result cannot be normalized and the owned values behind it leak. Such a
    // function is a full type copy candidate as well: a call fixing its parameter types routes to a
    // copy lowered at those types, inside which the inner call's types are settled and route in
    // turn (`GRC_NO_INNERTYPECOPYCALLS`).
    private static bool InnerTypeCopyCallsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INNERTYPECOPYCALLS") is null;

    // Full-copy calls left in a generic body because their parameter types are still abstract.
    private int _unroutedAbstractTypeCopyCalls;

    private void NoteUnroutedAbstractTypeCopyCall(ElementSpecializationCandidate candidate, List<TypeRef> parameterTypes)
    {
        if (InnerTypeCopyCallsEnabled
            && candidate.TypeCopy
            && !candidate.PartialOnly
            && _elementSpecializationDepth == 0
            && parameterTypes.Count == candidate.ChainArity)
        {
            _unroutedAbstractTypeCopyCalls++;
        }
    }

    // Whether the function just lowered left such a call behind while its own parameters hold a type
    // variable a call of it can settle.
    private bool SettlesUnroutedTypeCopyCalls(TypeRef functionType, int arity, int unroutedBefore)
    {
        if (!InnerTypeCopyCallsEnabled || _unroutedAbstractTypeCopyCalls == unroutedBefore)
        {
            return false;
        }

        HashSet<int> parameterVariables = [];
        TypeRef stage = Prune(functionType);
        for (int index = 0; index < arity; index++)
        {
            if (stage is not TypeRef.TFun function)
            {
                return false;
            }

            FtvType(function.Arg, parameterVariables);
            stage = Prune(function.Ret);
        }

        return parameterVariables.Count > 0;
    }
}
