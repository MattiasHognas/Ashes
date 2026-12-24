using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The hand-over of the owners an arena result borrows. A function whose result can hold a value
/// of a non-regular type returns it as an arena value, which owns nothing; when that result still
/// points into the call results the function kept until its return (a loop state borrowing a part
/// of each iteration's call result), the list keeping them cannot be released behind it, and no
/// caller knows it. A caller that names the function asks for the list: it passes, through bit 2
/// of the hidden ownership word, the address of a two-word arena cell holding the accept word and
/// the function's own identity. The function, finding both, writes the kept owners into the second
/// word and gives them up. The caller keeps them like a call result of its own that an arena value
/// borrows: until it returns, released there unless its own result reaches the call's.
/// </summary>
public sealed partial class Lowering
{
    private static bool KeptOwnerHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERHANDOVER") is null;

    // The first word of a request cell that has a second word: no hand-over mask sets this bit, and
    // a cell asking only for a tuple's parts starts cleared.
    private const long KeptOwnerAcceptWord = 1L << 57;

    // What a function hands over: its identity (odd, so never a cell's address) and the type of the
    // value holding the kept owners; whether it returns a closure they stand behind.
    private sealed record KeptOwnerContract(long Identity, TypeRef BagType, bool ReturnsClosure = false);

    // The request of the application being lowered: its cell, the call's result and its type, the
    // contract, and the parts of the result the callee may hand over beside the owners.
    private sealed record KeptOwnerRequest(int CellTemp, int CallTemp, KeptOwnerContract Contract, TypeRef ResultType, int[] Parts);

    private readonly Dictionary<string, KeptOwnerContract> _keptOwnerContracts = new(StringComparer.Ordinal);

    private (KeptOwnerContract Contract, TypeRef ResultType, bool IsLastApplication)? _appliedKeptOwnerContract;

    private KeptOwnerRequest? _keptOwnerRequest;

    // The contract of the function a call applies its last argument to, when the call can keep
    // what the function hands over.
    private KeptOwnerContract? KeptOwnerContractOf(Expr rootExpr, int argumentCount, TypeRef resultType)
    {
        return ResultHandsKeptOwnersOver(resultType) || HoldsClosuresInSight(resultType) || IsRecordHoldingClosure(resultType) || ReturnsArenaListBehindOwners(resultType) ? KeptOwnerContractAfter(rootExpr, argumentCount) : null;
    }

    // The contract of the function reached once a named function is applied to its first arguments.
    private KeptOwnerContract? KeptOwnerContractAfter(Expr rootExpr, int argumentCount)
        => GeneralRcEnabled && !_inCoroutineBody ? KeptOwnerContractOfNamedFunction(rootExpr, argumentCount) : null;

    private KeptOwnerContract? KeptOwnerContractOfNamedFunction(Expr rootExpr, int argumentCount)
    {
        if (!KeptOwnerHandOverEnabled
            || _keptOwnerContracts.Count == 0
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return null;
        }

        for (int i = 1; i < argumentCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return null;
            }

            label = nextLabel;
        }

        return _keptOwnerContracts.GetValueOrDefault(label);
    }

    // The ownership word of a call asking for the kept owners: the cell's address under the request
    // bit, beside whatever the call already passes.
    private int EmitKeptOwnerRequestWord(int ownershipWordTemp, KeptOwnerContract contract, out int cellTemp)
    {
        cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16));
        int acceptTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(acceptTemp, KeptOwnerAcceptWord));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, acceptTemp));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, contract.Identity));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, identityTemp));
        int requestTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestTemp, TupleResultPartsRequestBit));
        int requestWordTemp = NewTemp();
        Emit(new IrInst.OrInt(requestWordTemp, requestTemp, cellTemp));
        if (ownershipWordTemp < 0)
        {
            return requestWordTemp;
        }

        int wordTemp = NewTemp();
        Emit(new IrInst.OrInt(wordTemp, requestWordTemp, ownershipWordTemp));
        return wordTemp;
    }

    // Notes the contract of the callee the application of argument `index` may ask, and answers
    // the argument's position in the callee's summary.
    private int NotingKeptOwnerContract(Expr rootExpr, List<Expr> arguments, int index, TypeRef resultType)
    {
        bool isLast = index == arguments.Count - 1;
        KeptOwnerContract? asked = isLast && !OffersListToGenericFunction(rootExpr, arguments, resultType) ? KeptOwnerContractOf(rootExpr, arguments.Count, resultType) ?? UnnamedKeptOwnerContract(resultType) ?? UnnamedClosureHolderContract(rootExpr, resultType) ?? UnnamedArenaListContract(rootExpr, resultType) : null;
        asked ??= isLast ? TaskBodyKeptOwnerContract(rootExpr, arguments.Count, resultType) : null;
        _appliedKeptOwnerContract = (asked ?? ClosureResultKeptOwnerContract(rootExpr, index)) is { } contract
            ? (contract, resultType, isLast)
            : null;
        if (_appliedKeptOwnerContract is null && AsksOwnersBehindUnnamedClosure(rootExpr, isLast, resultType))
        {
            _appliedKeptOwnerContract = (ErasedKeptOwnerContract, resultType, isLast);
        }

        NoteUnknownStageOwnersOfCall(rootExpr, arguments, isLast, resultType);
        return SummaryParameterIndex(arguments, index);
    }

    /// <summary>
    /// After the call is finished: the kept owners the callee wrote into the request cell are
    /// pushed onto a list of this function's own, released at its return unless its result reaches
    /// the call's result. A cell still holding the identity was answered by no one.
    /// </summary>
    private (int, TypeRef) ReceiveKeptOwners((int, TypeRef) result)
    {
        KeepReferencesBehindFinishedCall();
        KeptOwnerRequest? request = _keptOwnerRequest;
        _keptOwnerRequest = null;
        ReceiveUnknownStageOwners(result.Item1);
        if (request is null)
        {
            return result;
        }

        MoveRestoredHandOverMaskCellToStack(request.CellTemp);
        if (_inCoroutineBody)
        {
            ReceiveTaskBodyKeptOwners(request);
            return result;
        }

        EmitKeptOwnerReceipt(request);
        ReceivePartsBesideKeptOwners(request);
        return result;
    }

    private void EmitKeptOwnerReceipt(KeptOwnerRequest request)
    {
        NoteOwnersBesideHolder(request);
        string doneLabel = NewLabel("kept_owners_none");
        int bagTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(bagTemp, request.CellTemp, 8));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, request.Contract.Identity));
        int answeredTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(answeredTemp, bagTemp, identityTemp));
        Emit(new IrInst.JumpIfFalse(answeredTemp, doneLabel));
        EmitSkipUnlessReferenceCounted(bagTemp, doneLabel);
        int keptSlot = NewLocal();
        TypeRef keptType = request.Contract.BagType;
        int keptTemp = bagTemp;
        if (_tcoCtx is not null || keptType is TypeRef.TFun)
        {
            // A loop runs the call once per iteration: each answer is pushed onto a list, and so is
            // an owner of no known type, which is handed on as an element of one.
            keptType = new TypeRef.TList(keptType);
            int previousTemp = NewTemp();
            Emit(new IrInst.LoadLocal(previousTemp, keptSlot));
            keptTemp = NewTemp();
            Emit(new IrInst.Alloc(keptTemp, 16, RuntimeManaged: true));
            Emit(new IrInst.StoreMemOffset(keptTemp, 0, bagTemp));
            Emit(new IrInst.StoreMemOffset(keptTemp, 8, previousTemp));
        }

        Emit(new IrInst.StoreLocal(keptSlot, keptTemp));
        Emit(new IrInst.Label(doneLabel));
        RegisterReceivedKeptOwners(keptSlot, keptType, request);
        _receivedKeptOwnerBagSlots.Add((_inst, keptSlot));
        _keptOwnerContractsAsked[(_inst, keptSlot)] = (request.CallTemp, request.Contract);
    }

    // The slots a return looks for owners in: a list of kept call results, a bag a callee handed
    // over, a plain slot the arena result borrows and a field of a loop's replaced cell.
    private bool MayHoldKeptOwner(GeneralRcOwnedSlot owned)
        => owned.KeptOf >= 0
            || owned.HandedOwnersOf >= 0
            || IsPlainSlotBehindArenaResult(owned)
            || IsReplacedCellFieldSlot(owned);

    // What such a slot must hold to go to the caller that asks.
    private bool HoldsHandedOnOwner(GeneralRcOwnedSlot owned, TypeRef resultType)
        => IsKeptOwnerType(owned.Type)
            || IsOwnerListBehindArenaValue(owned)
            || IsLetOwnerBehindUncopiedResult(owned)
            || IsReceivedKeptOwnerBag(owned)
            || IsReplacedCellFieldSlot(owned)
            || IsUncopiedClosureBehindDeclinedResult(owned, resultType)
            || IsPlainOwnerBehindDeclinedResult(owned, resultType)
            || IsOwnerBehindDeclinedClosure(owned, resultType)
            || IsPlainOwnerBehindDeclinedResult(owned, resultType)
            || IsPlainOwnerBehindArenaList(owned, resultType)
            || IsLoopClosureParameterOwner(owned);

    // What a function returning a value of a closure and counted fields hands over behind it. A slot
    // may hold the returned value itself, so a slot goes only for what it is known to hold: a bag a
    // callee handed over, the stages a call applied, the fields of a loop's replaced cells (no other
    // owner has those) and a closure the arena result still borrows.
    private bool StandsBehindMixedHolder(GeneralRcOwnedSlot owned)
        => IsReceivedKeptOwnerBag(owned)
            || IsKeptStageList(owned)
            || IsReplacedCellOwner(owned)
            || IsParkedSuccessorList(owned)
            || IsArgumentRetainList(owned)
            || IsClosureListBehindHolder(owned)
            || IsViewedOwnerBehindMixedHolder(owned)
            || (Prune(owned.Type) is TypeRef.TFun && IsPlainSlotBehindArenaResult(owned));

    // The slots holding a bag a callee answered a request with. Whatever the bag's type, a
    // function whose result still borrows it hands it on as it is: its type is a contract's, which
    // the caller that receives it releases by.
    private readonly HashSet<(List<IrInst> Body, int Slot)> _receivedKeptOwnerBagSlots = [];

    private bool IsReceivedKeptOwnerBag(GeneralRcOwnedSlot owned)
        => UnifiedKeptOwnersEnabled && owned.HandedOwnersOf >= 0 && _receivedKeptOwnerBagSlots.Contains((_inst, owned.Slot));

    // Whether the return being lowered hands owners over. A result with a declined closure inside
    // is answered by ResultHandsKeptOwnersOver, and a loop returning one still needs the keeps of
    // its earlier iterations, which only HandsOwnersOnWithClosures switches on: it is asked first
    // there, and the one hand-over carries what it kept.
    private bool HandsOwnersOverAtReturn(TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
        => (BorrowsOwnersBehindDeclinedClosure(resultType) && HandsOwnersOnWithClosures(resultType, kept, inLoop))
            || ResultHandsKeptOwnersOver(resultType)
            || (!inLoop && ReturnsArenaListBehindOwners(resultType))
            || HandsOwnersOnWithClosures(resultType, kept, inLoop)
            || HandsKeptOwnersOnWithClosure(resultType, kept)
            || HandsBagsOnBehindLoopsArenaList(resultType, kept, inLoop);

    /// <summary>
    /// At the return of a function whose arena result keeps the lists of its kept call results
    /// from release: when the caller asked for them, they are written into its request cell and the
    /// slots cleared; any other caller leaves them where they were.
    /// </summary>
    private void HandOverKeptOwners(string label, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop = false)
    {
        kept = BagsAloneBehindLoopsArenaList(resultType, kept, inLoop);
        List<GeneralRcOwnedSlot> keptAtReturn = kept;
        if (!KeptOwnerHandOverEnabled || !GeneralRcEnabled || _inCoroutineBody || !HandsOwnersOverAtReturn(resultType, kept, inLoop))
        {
            return;
        }

        // A declined closure inside an aggregate borrows the function's own slots too
        // (BorrowsOwnersBehindDeclinedClosure): every kept slot is handed over, not only received
        // ones, and its caller asks through the result's type, not as for a returned closure.
        bool returnsClosure = !BorrowsOwnersBehindDeclinedClosure(resultType)
            && (IsClosureResultWithOwners(resultType) || (ClosureLoopKeptOwnerEnabled && !ResultHandsKeptOwnersOver(resultType) && !ReturnsArenaListBehindOwners(resultType)));
        if (returnsClosure && !(ClosureLoopKeptOwnerEnabled && inLoop && HoldsClosuresInSight(resultType)))
        {
            kept = [.. kept.Where(owned => IsHandedOnBehindReturnedClosure(owned, resultType))];
        }

        kept = OfferViewedValuesBehindMixedHolder(kept, resultType);
        List<GeneralRcOwnedSlot> lists = [.. kept.Where(owned => MayHoldKeptOwner(owned) && (HoldsHandedOnOwner(owned, resultType) || IsValueBehindMixedHolder(owned, resultType) || (inLoop && IsLoopValueBehindMixedResult(owned, resultType))))];
        if (IsMixedHolderResult(resultType) && Prune(resultType) is TypeRef.TNamedType)
        {
            lists = [.. lists.Where(owned => StandsBehindMixedHolder(owned) || IsValueBehindMixedHolder(owned, resultType) || (inLoop && IsLoopValueBehindMixedResult(owned, resultType)))];
            ReleaseReceivedBagsBehindCountedMixedResult(lists);
        }

        if (lists.Count == 0)
        {
            return;
        }

        PushHandedOwnersToUnknownCaller(resultType, lists);
        _keptOwnersHandedOverBody = _inst;
        List<GeneralRcOwnedSlot> filledInLater = [.. ClosuresFilledInBehindDeclinedCopy(resultType, keptAtReturn, lists, inLoop), .. ValuesFilledInBehindKeptArenaResult(resultType, keptAtReturn, lists, inLoop)];
        if (!inLoop && filledInLater.TrueForAll(HoldsForwardedCallsResultOnly) && AnswersWithForwardedCallsContract(label, lists))
        {
            return;
        }

        EmitKeptOwnerBagHandOver(label, resultType, lists, returnsClosure, filledInLater);
    }

    // The body whose return last handed kept owners over.
    private List<IrInst>? _keptOwnersHandedOverBody;

    // Writes the slots' values into the asking caller's request cell, as the bag of the function's
    // contract, and clears the slots. The bag has an empty place for each slot of `filledInLater`,
    // which keeps its value.
    private void EmitKeptOwnerBagHandOver(string label, TypeRef resultType, List<GeneralRcOwnedSlot> lists, bool returnsClosure, List<GeneralRcOwnedSlot>? filledInLater = null)
    {
        List<GeneralRcOwnedSlot> places = filledInLater is { Count: > 0 } ? [.. lists, .. filledInLater] : lists;
        TypeRef bagType = places.Count == 1 ? HandedOwnerType(places[0]) : new TypeRef.TTuple([.. lists.Select(HandedOwnerType), .. places.Skip(lists.Count).Select(FilledInLaterPlaceType)]);
        if (!_keptOwnerContracts.TryGetValue(label, out KeptOwnerContract? contract))
        {
            contract = new KeptOwnerContract((2L * (_keptOwnerContracts.Count + 1)) + 1, bagType, returnsClosure);
            _keptOwnerContracts[label] = contract;
        }

        AssertBagAgreesWithContract(label, contract, places.Count, places.Count > lists.Count);
        int bagSlot = places.Count > lists.Count ? EmitBagSlotForClosuresFilledInLater(lists, filledInLater!, returnsClosure) : -1;
        string skipLabel = NewLabel("kept_owners_not_requested");
        int cellTemp = EmitKeptOwnerRequestCell(contract, skipLabel);
        EmitSkipHandOverBehindCountedMixedResult(resultType, skipLabel);
        EmitOneOwnerPerSharedClosureResult(lists);
        int[] valueTemps = [.. lists.Select(EmitHandedOwnerValue), .. places.Skip(lists.Count).Select(_ => EmitEmptyKeptOwnerPlace())];
        int bagTemp = valueTemps[0];
        if (valueTemps.Length > 1)
        {
            if (places.Skip(lists.Count).All(place => Prune(place.Type) is TypeRef.TFun))
            {
                EmitSkipEmptyKeptOwnerBag([.. valueTemps.Take(lists.Count)], skipLabel);
            }

            bagTemp = NewTemp();
            Emit(new IrInst.Alloc(bagTemp, valueTemps.Length * 8, RuntimeManaged: true));
            for (int i = 0; i < valueTemps.Length; i++)
            {
                Emit(new IrInst.StoreMemOffset(bagTemp, i * 8, valueTemps[i]));
            }

            if (bagSlot >= 0)
            {
                Emit(new IrInst.StoreLocal(bagSlot, bagTemp));
            }
        }

        Emit(new IrInst.StoreMemOffset(cellTemp, 8, EmitErasedKeptOwnerWhenUnnamed(cellTemp, bagTemp, bagType)));
        foreach (GeneralRcOwnedSlot owned in lists)
        {
            ClearHandedOverSlot(owned, resultType);
        }

        Emit(new IrInst.Label(skipLabel));
    }

    // The caller's request cell, read out of the ownership word; jumps to the label unless the
    // request bit is set, the cell starts with the accept word and its second word still names
    // this function.
    private int EmitKeptOwnerRequestCell(KeptOwnerContract contract, string skipLabel)
    {
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        int requestBitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestBitTemp, TupleResultPartsRequestBit));
        int requestedBitsTemp = NewTemp();
        Emit(new IrInst.AndInt(requestedBitsTemp, wordTemp, requestBitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int requestedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(requestedTemp, requestedBitsTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(requestedTemp, skipLabel));
        int addressBitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(addressBitsTemp, TupleResultPartsMaskAddressBits));
        int cellTemp = NewTemp();
        Emit(new IrInst.AndInt(cellTemp, wordTemp, addressBitsTemp));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, cellTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        int firstTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(firstTemp, cellTemp, 0));
        int acceptTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(acceptTemp, KeptOwnerAcceptWord));
        int acceptsTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(acceptsTemp, firstTemp, acceptTemp));
        Emit(new IrInst.JumpIfFalse(acceptsTemp, skipLabel));
        int namedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(namedTemp, cellTemp, 8));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, contract.Identity));
        Emit(new IrInst.JumpIfFalse(EmitKeptOwnerNamedHere(namedTemp, identityTemp), skipLabel));
        return cellTemp;
    }
}
