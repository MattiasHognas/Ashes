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

    // The owners the hand-over selected, pushed when the caller offered its list and no request cell:
    // the same slots under the same conditions, in a loop's return too. The hand-over that follows
    // finds the slots empty.
    private void PushHandedOwnersToUnknownCaller(TypeRef resultType, List<GeneralRcOwnedSlot> lists)
    {
        List<GeneralRcOwnedSlot> pushed = [.. lists.Where(owned => !ContainsUnresolvedLayoutType(owned.Type, []))];
        if (!PushesKeptOwnersBehindClosure(resultType) || pushed.Count == 0)
        {
            return;
        }

        _keptOwnerPushingLabels.UnionWith(_loweringFunctionLabels);
        string skipLabel = NewLabel("kept_owners_not_offered_a_list");
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        EmitJumpUnlessMaskBit(wordTemp, UnknownStageOwnersRequestBit, skipLabel);
        EmitSkipHandOverBehindCountedMixedResult(resultType, skipLabel);
        EmitOneOwnerPerSharedClosureResult(pushed);
        foreach (GeneralRcOwnedSlot owned in pushed)
        {
            string absentLabel = NewLabel("kept_owner_to_push_absent");
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
            EmitSkipUnlessReferenceCounted(valueTemp, absentLabel);
            EmitUnknownOwnerPush(EmitOwningClosure(valueTemp, owned.Type));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            Emit(new IrInst.Label(absentLabel));
        }

        Emit(new IrInst.Label(skipLabel));
    }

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
