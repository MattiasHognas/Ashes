namespace Ashes.Semantics;

// A closure that never reads its argument (`given (_u) -> join("")(names)`) leaves its parameter's
// type open, so the function returning it in a tuple, a list or a constructor has a result type with
// a variable in it, while each caller sees an instance (`(Int -> Str, Int)`). The variable stands
// inside the function type only: the value is laid out the same for every instance, and a closure of
// an open type is never counted data. The function answers a caller's request for the owners behind
// such a result, and a caller whose own view of the type is open asks. A variable that is itself a
// part of the result (`(a, Int -> Str)`) still declines, since nothing says what that part is
// (GRC_NO_OPENCLOSURERESULTOWNERS).
public sealed partial class Lowering
{
    private static bool OpenClosureResultOwnersEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPENCLOSURERESULTOWNERS") is null;

    private bool HasVariableBesideClosures(TypeRef resultType)
        => OpenClosureResultOwnersEnabled
            ? HasVariableOutsideFunctions(resultType)
            : HasFreeTypeVariables(resultType);

    private bool HasVariableOutsideFunctions(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TFun => false,
            TypeRef.TList list => HasVariableOutsideFunctions(list.Element),
            TypeRef.TTuple tuple => tuple.Elements.Any(HasVariableOutsideFunctions),
            TypeRef.TNamedType named => named.TypeArgs.Any(HasVariableOutsideFunctions),
            var other => HasFreeTypeVariables(other),
        };
}
