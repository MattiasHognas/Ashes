namespace Ashes.Semantics;

// A generic function whose result is a bare type variable that a parameter's type carries (a closure
// parameter `lower` applied last: `let routed = grow(state) in lower(1)(routed)`): lowered once, the
// result may be any value, the let's own value or an arena cell holding it among them (a generic
// callee returns its borrowed argument as it is, or wraps it unretained), so the owned slots the
// result may reach are kept unreleased and leak whenever the result is something else. Such a
// function is copied per concrete instantiation at its saturating calls, as a function with an
// unresolved result layout is: each copy sees the result type its call settles, releases the slots
// that type cannot hold, and takes the call's result under the full contract where it can
// (GRC_NO_ABSTRACTRESULTKEPTSLOTCOPIES).
public sealed partial class Lowering
{
    private static bool AbstractResultKeptSlotCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ABSTRACTRESULTKEPTSLOTCOPIES") is null;

    // The returns lowered inside a function body that kept owned slots behind a result of bare
    // type-variable type.
    private int _abstractResultKeptSlotCount;

    private void NoteOwnedSlotsKeptBehindAbstractResult(TypeRef resultType, int keptCount)
    {
        if (keptCount > 0
            && _lambdaDepth > 0
            && _elementSpecializationDepth == 0
            && Prune(resultType) is TypeRef.TVar or TypeRef.TTypeParam)
        {
            _abstractResultKeptSlotCount++;
        }
    }

    // Whether the function just lowered kept owned slots behind its abstract result, and that result,
    // once every curried parameter is applied, is a type variable a parameter's type carries, so a
    // call fixing the parameter types settles it.
    private bool KeepsOwnedSlotsBehindSettledAbstractResult(TypeRef functionType, int arity, int countBefore)
    {
        if (!AbstractResultKeptSlotCopiesEnabled || _abstractResultKeptSlotCount <= countBefore)
        {
            return false;
        }

        HashSet<int> parameterVariables = [];
        TypeRef result = Prune(functionType);
        for (int index = 0; index < arity; index++)
        {
            if (result is not TypeRef.TFun function)
            {
                return false;
            }

            FtvType(function.Arg, parameterVariables);
            result = Prune(function.Ret);
        }

        if (result is not TypeRef.TVar)
        {
            return false;
        }

        HashSet<int> resultVariables = [];
        FtvType(result, resultVariables);
        return resultVariables.Count > 0 && resultVariables.IsSubsetOf(parameterVariables);
    }
}
