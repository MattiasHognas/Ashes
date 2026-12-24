using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ClosureResultKeptOwnerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURERESULTKEPTOWNER") is null;

    // A function returning a closure over a part of an arena value (`match freshen(xs)([])(start)
    // with | (st, _) -> (given (u) -> ...st...)`): the closure borrows the owners the call handed
    // over with that value, and its own type says nothing of what it holds. Only owners received
    // for an arena value of a non-regular type, or kept beside a loop's chain of successor closures
    // (Lowering.SuccessorClosureCellOwners.cs), are handed on with it; a closure's other captures
    // are owned the ordinary way.
    private bool HandsKeptOwnersOnWithClosure(TypeRef resultType, List<GeneralRcOwnedSlot> kept)
        => ClosureResultKeptOwnerEnabled
            && IsClosureResultWithOwners(resultType)
            && kept.Exists(owned => (owned.HandedOwnersOf >= 0 && HandsOwnerOnWithClosure(owned)) || IsOwnerBehindDeclinedClosure(owned, resultType) || IsReplacedCellOwner(owned));

    // A value the function owns and its returned closure still reaches (`make n = pick([Item(name, tags
    // = labels(n))])(1)`, the closure over a record holding the list `labels` returned). A closure of
    // an admitted type is counted and owns its captures; one of a declined type stays in the arena and
    // borrows them, and the value was left to nobody whenever the closure had no arena copy to
    // release it behind (Lowering.IndependentResultCopy.cs). The lowering that only collects the
    // gate's facts declines every type and hands nothing over (GRC_NO_OWNERBEHINDDECLINEDCLOSURE).
    private bool IsOwnerBehindDeclinedClosure(GeneralRcOwnedSlot owned, TypeRef resultType)
        => ReturnsDeclinedClosure(resultType)
            && (IsPlainOwnedValueSlot(owned) || IsLoopValueBehindDeclinedClosure(owned))
            && IsPlainSlotBehindArenaResult(owned);

    // The same value made in the body of a loop (`if i == n then (if c then st else cl(st(Unit))) else
    // loop(i + 1)(n)(st)`: the text the exit's own closure captures). Its slot belongs to the loop's
    // rounds and holds what the round that returns left in it (GRC_NO_LOOPVALUEBEHINDDECLINEDCLOSURE).
    private bool IsLoopValueBehindDeclinedClosure(GeneralRcOwnedSlot owned)
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPVALUEBEHINDDECLINEDCLOSURE") is null
            && owned is { Loop: not null, HandedOwnersOf: < 0, KeptOf: < 0, HandedOverParts: false }
            && IsKeptOwnerReleasableType(owned.Type);

    private bool ReturnsDeclinedClosure(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNERBEHINDDECLINEDCLOSURE") is null
            && _closureLabelFacts is not null
            && Prune(resultType) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && !IsClosureTypeAdmitted(function);

    // A closure, or a list of closures that stay in the arena.
    private bool IsClosureResultWithOwners(TypeRef resultType)
        => Prune(resultType) is TypeRef.TFun || IsDeclinedClosureResultType(resultType) || IsRecordHoldingClosure(resultType);

    // The contract of the function the application of argument `index` calls, when that function
    // returns a closure with owners to hand on. An application that is not the call's last can ask
    // it too: the closure it returns is applied right away.
    private KeptOwnerContract? ClosureResultKeptOwnerContract(Expr rootExpr, int index)
        => ClosureResultKeptOwnerEnabled
            && KeptOwnerContractAfter(rootExpr, index + 1) is { ReturnsClosure: true } contract
            ? contract
            : null;

    // Takes the owners an application handed over with the closure it returned. The call's last
    // application is settled where the call is finished.
    private void ReceiveOwnersOfIntermediateClosure(bool isLastApplication)
    {
        if (!isLastApplication)
        {
            ReceiveKeptOwners((-1, new TypeRef.TNever()));
        }
    }
}

/// <summary>
/// A closure result can be handed over itself (the callee writes its mask into the request cell's
/// first word) and have owners behind it as well, so its caller asks for both in one cell: the
/// accept word, and a second word naming the function, or no one when it has no contract this
/// lowering knows (a parameter returning a closure, a function handing such a closure on). Only a
/// program declaring a non-regular type, or with a function already found to hand such owners on
/// with a closure, has them.
/// </summary>
public sealed partial class Lowering
{
    private static bool UnnamedClosureKeptOwnerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_UNNAMEDCLOSUREKEPTOWNER") is null;

    // The second word of the request cell being emitted, when it asks for owners too.
    private long? _closureRequestIdentity;

    // An application that is not the call's last asks only a callee with no name: a named
    // function's stages are followed to their own contract.
    private bool AsksOwnersBehindUnnamedClosure(Expr rootExpr, bool isLastApplication, TypeRef resultType)
        => UnnamedClosureKeptOwnerEnabled
            && ErasedKeptOwnerEnabled
            && KeptOwnerHandOverEnabled
            && RequestsWholeClosureResult(resultType)
            && (isLastApplication || !TryResolveKnownFunctionLabel(rootExpr, out _))
            && (_typeSymbols.Values.Any(IsNonRegularTypeDeclaration)
                || (SuccessorClosureCellOwnersEnabled && _keptOwnerContracts.Any(contract => contract.Value.ReturnsClosure && !IsDeclinedCopyContractOnly(contract.Key))));

    // A list or tuple of closures is asked for the same way when the call asks for it whole.
    private bool AsksForClosureBesideKeptOwners(TypeRef? resultType, int[]? tupleResultParts)
        => UnnamedClosureKeptOwnerEnabled
            && resultType is not null
            && (RequestsWholeClosureResult(resultType)
                || ReferenceEquals(tupleResultParts, FreshClosureTupleParts)
                || (tupleResultParts is { Length: 0 } && ((ClosureLoopKeptOwnerEnabled && HoldsClosuresInSight(resultType)) || IsRecordHoldingClosure(resultType))));

    // The request's cell when it asks for the owners too; false for any other request, whose cell
    // is one cleared word.
    private bool EmitOwnersRequestCellBesideClosure(int cellTemp)
    {
        if (_closureRequestIdentity is not { } identity)
        {
            return false;
        }

        _closureRequestIdentity = null;
        Emit(new IrInst.Alloc(cellTemp, 16));
        int acceptTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(acceptTemp, KeptOwnerAcceptWord));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, acceptTemp));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, identity));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, identityTemp));
        return true;
    }

    // Notes the request just emitted, so the owners are received like any others.
    private void NoteOwnersRequestBesideClosure(int callTemp, KeptOwnerContract contract, TypeRef resultType)
    {
        if (_inst.FindLast(instruction => instruction is IrInst.CallClosure) is IrInst.CallClosure call
            && call.Target == callTemp
            && _tupleResultPartsRequests.TryGetValue(call, out TupleResultPartsRequest? request))
        {
            _keptOwnerRequest = new KeptOwnerRequest(request.MaskCellTemp, callTemp, contract, resultType, []);
        }
    }
}
