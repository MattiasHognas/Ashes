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
            ? tuple.Elements.All(element => IsTypeVariable(Prune(element)) || IsListOfOpenElement(element) || IsKnownPartBesideClosures(element))
            : IsKnownPartBesideClosures(pruned);
    }

    // A part that is a list of a variable's type (the `[]` of `([Cell(prev)], ["a"], [])`, whose
    // element type only the caller knows) says as little as a part of a variable's type and stands
    // in the way of the hand-over no more than one does: with it the function answered nothing, and
    // the list its cell reads was left to nobody (GRC_NO_OPENLISTELEMENTPART).
    private bool IsListOfOpenElement(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_OPENLISTELEMENTPART") is null
            && Prune(type) is TypeRef.TList list
            && IsTypeVariable(Prune(list.Element));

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

    // A call whose result has such a part and no other open one (`let v = lp(0)(n)([])`, bound
    // before anything names the element) asks for an arena result, and asked for no owners beside
    // it: the request for an arena value says where the tuple is built, not who releases what its
    // cells read. It asks for both.
    private bool AsksOwnersBesideArenaResult(TypeRef resultType)
        => (Prune(resultType) is TypeRef.TTuple tuple
                && tuple.Elements.Any(IsListOfOpenElement)
                && tuple.Elements.All(element => IsListOfOpenElement(element) || !ContainsUnresolvedLayoutType(Prune(element), [])))
            || IsOpenConstructorOverClosure(resultType);

    // The same for a constructor over a closure whose type leaves a parameter open: a loop that
    // answers `Ok(b)` only, so nothing says what its error is. The loop hands the owners behind its
    // exit's cell to a caller that asks, and this one asked for the arena value alone
    // (GRC_NO_OWNERSBESIDEOPENCONSTRUCTOR).
    private bool IsOpenConstructorOverClosure(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNERSBESIDEOPENCONSTRUCTOR") is null
            && Prune(resultType) is TypeRef.TNamedType named
            && named.TypeArgs.Any(argument => IsTypeVariable(Prune(argument)))
            && named.TypeArgs.All(argument => IsTypeVariable(Prune(argument)) || !ContainsUnresolvedLayoutType(Prune(argument), []))
            && IsRecordHoldingClosure(named);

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
