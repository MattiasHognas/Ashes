using Ashes.Frontend;

namespace Ashes.Semantics;

// A function returning a closure of a declined type beside other values (`let make n = let names = ..
// in (n, delayList(names))`), called through a parameter of a generic function that keeps the result
// (`let recursive keep make n acc = .. keep(make)(n - 1)(make(n) :: acc)`). The generic function sees
// a type variable, so it asks for no owners, and the owners `make` keeps for the result were left to
// nobody. It hands its caller's list of owners on with the call already
// (Lowering.UnknownStageOwner.cs): the function pushes the owners onto that list, and the caller,
// which knows the type and what its own result reaches, releases them
// (GRC_NO_KEPTOWNERSTOUNKNOWNCALLER).
public sealed partial class Lowering
{
    private static bool KeptOwnersToUnknownCallerEnabled
        => UnknownStageArgumentOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERSTOUNKNOWNCALLER") is null;

    private bool PushesKeptOwnersBehindClosure(TypeRef resultType)
        => KeptOwnersToUnknownCallerEnabled && BorrowsOwnersBehindDeclinedClosure(resultType);

    // Behind such a result the lists of owners the function received or made are pushed too.
    private bool IsOwnerPushedBehindClosure(GeneralRcOwnedSlot owned, TypeRef resultType)
        => PushesKeptOwnersBehindClosure(resultType)
            && !owned.Predecessor
            && !ContainsUnresolvedLayoutType(owned.Type, [])
            && (IsOwnerListBehindArenaValue(owned) || IsReceivedKeptOwnerBag(owned) || IsLetOwnerBehindUncopiedResult(owned));

    // A loop handing nothing of a round on releases the owners of a call's result with the round.
    private bool LoopTakesOwnersBehindClosure(TypeRef resultType)
        => PushesKeptOwnersBehindClosure(resultType) && LoopHandsOnOnlySelfOwningValues();

    // Compiled for one type (`keep` for a list of pairs of a number and a function), the generic
    // function knows what the unnamed callee returns, but not that a closure in it is open or of a
    // declined type where it is made: it asks for the owners whenever it sees a closure in the result,
    // as a call of a named function does.
    private KeptOwnerContract? UnnamedClosureHolderContract(Expr rootExpr, TypeRef resultType)
        => KeptOwnersToUnknownCallerEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && _closureLabelFacts is not null
            && HoldsClosuresInSight(resultType)
            && !TryResolveKnownFunctionLabel(rootExpr, out _)
            ? ErasedKeptOwnerContract
            : null;

    // A named function that hands its caller's list of owners to a closure it cannot name, compiled
    // once for every type, answers no other request: its caller offers the list.
    private bool OffersListToGenericFunction(Expr rootExpr, List<Expr> arguments, TypeRef resultType)
        => KeptOwnersToUnknownCallerEnabled
            && KeptOwnerContractAfter(rootExpr, arguments.Count) is null
            && CalleeMayApplyUnknownStages(rootExpr, arguments.Count)
            && TakesUnknownStageOwners(resultType)
            && !HandsNoStageOver(rootExpr, arguments);
}
