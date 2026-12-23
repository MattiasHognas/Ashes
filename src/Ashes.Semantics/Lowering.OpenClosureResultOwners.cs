namespace Ashes.Semantics;

// A closure that never reads its argument (`given (_u) -> join("")(names)`) leaves its parameter's
// type open, so the function returning it in a tuple, a list or a constructor has a result type with
// a variable in it, while each caller sees an instance (`(Int -> Str, Int)`). The variable stands
// inside the function type only: the value is laid out the same for every instance, and a closure of
// an open type is never counted data. The function answers a caller's request for the owners behind
// such a result, and a caller whose own view of the type is open asks
// (GRC_NO_OPENCLOSURERESULTOWNERS).
//
// A tuple that is the result itself may also hold a value of a variable's type beside the closure
// (`beside x (v) = (x, delayList(names))`). The element is one word whatever it is, and the owners
// handed over are the function's own, kept for the closure: the element is neither read nor
// released (GRC_NO_OWNERSBESIDEOPENELEMENT). Anywhere else a variable that is a part of the result
// declines, since nothing says what that part is.
public sealed partial class Lowering
{
    private static bool OpenClosureResultOwnersEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPENCLOSURERESULTOWNERS") is null;

    private static bool OwnersBesideOpenElementEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNERSBESIDEOPENELEMENT") is null;

    // Whether every part of the result that could hold an owner is of a known type.
    private bool HasKnownPartsBesideClosures(TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        return pruned is TypeRef.TTuple tuple && OpenClosureResultOwnersEnabled && OwnersBesideOpenElementEnabled
            ? tuple.Elements.All(element => IsTypeVariable(Prune(element)) || IsKnownPartBesideClosures(element))
            : IsKnownPartBesideClosures(pruned);
    }

    private bool IsKnownPartBesideClosures(TypeRef type)
        => !ContainsUnresolvedLayoutType(Prune(type), [])
            && !(OpenClosureResultOwnersEnabled ? HasVariableOutsideFunctions(type) : HasFreeTypeVariables(type));

    private static bool IsTypeVariable(TypeRef type)
        => type is TypeRef.TVar or TypeRef.TTypeParam;

    // The named function's contract says it answers with owners, or the callee has no name and may, and
    // the tuple holds a closure.
    private bool AnswersWithOwnersBesideClosure(KeptOwnerContract contract, TypeRef.TTuple tuple)
        => OwnersBesideOpenElementEnabled
            && (contract is { Identity: not UnnamedKeptOwnerIdentity, ReturnsClosure: false } || (KeptOwnersToUnknownCallerEnabled && contract.Identity == UnnamedKeptOwnerIdentity))
            && HoldsClosuresInSight(tuple);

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
