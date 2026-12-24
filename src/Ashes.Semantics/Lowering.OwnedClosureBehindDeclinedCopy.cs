namespace Ashes.Semantics;

// A function returning an arena closure that captures an owned counted closure and an arena list
// (`let g = single(src) in wrap3(g)(src)("3")`, the closure `wrap3` returns of a declined type).
// Asked for its result, the function copies it onto the counted heap, and the copy's normalizer
// declines: a list capture that is not counted is never copied. The copy is freed again and the
// arena closure returned as it was, still borrowing `g`, so `g` can not be released there, and the
// slot holding it was left to nobody. On that branch alone the owned closures are handed to the
// caller that asks for the owners behind the result, as the kept owners of a call are, and their
// slots cleared; a copy that owns its captures releases them as before. A return that hands
// other kept owners over leaves an empty place for each closure in their bag, filled in on the
// declined branch (GRC_NO_OWNEDCLOSUREBEHINDDECLINEDCOPY).
public sealed partial class Lowering
{
    private static bool OwnedClosureBehindDeclinedCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDCLOSUREBEHINDDECLINEDCOPY") is null;

    // The functions, by label, whose kept-owner contract was made for this hand-over.
    private readonly HashSet<string> _declinedCopyOwnerLabels = new(StringComparer.Ordinal);

    // Such a contract does not make every unnamed closure call of the program ask for owners. A
    // function asked copies the closure it returns, and only that closure's own captures decide
    // whether the copy is kept: `foldLeft(folder)(state)`, asked by nobody before, copied `folder`
    // inside it without the captures `folder` has, and the copy outlived them
    // (GRC_NO_DECLINEDCOPYCONTRACTAPART).
    private bool IsDeclinedCopyContractOnly(string label)
        => _declinedCopyOwnerLabels.Contains(label)
            && Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCOPYCONTRACTAPART") is null;

    // The bag the return being lowered handed over with empty places: the slot holding it, zero
    // when no caller asked or no owner was there to hand over yet, and the place of each closure;
    // and the slots of all its places, for a bag made only when a closure is filled in.
    private (List<IrInst> Body, int BagSlot, List<(GeneralRcOwnedSlot Owned, int Place)> Places, List<GeneralRcOwnedSlot> AllPlaces, bool ReturnsClosure)? _closurePlacesInHandedBag;

    private static bool EmptyKeptOwnerBagSkipped
        => Environment.GetEnvironmentVariable("GRC_NO_EMPTYOWNERBAG") is null;

    // A bag of several places none of which holds anything is not handed over: the caller keeps
    // whatever bag it gets, and one whose own result may still read the call's never releases it.
    // Each application of a stage with a place to fill in later cost a tuple, its wrapper and the
    // list cell the caller put it in. Only a bag whose later places are closures', which are handed
    // on in a bag of their own when none was made (GRC_NO_EMPTYOWNERBAG).
    private void EmitSkipEmptyKeptOwnerBag(IReadOnlyList<int> valueTemps, string skipLabel)
    {
        if (!EmptyKeptOwnerBagSkipped)
        {
            return;
        }

        int anyTemp = valueTemps[0];
        foreach (int valueTemp in valueTemps.Skip(1))
        {
            int joinedTemp = NewTemp();
            Emit(new IrInst.OrInt(joinedTemp, anyTemp, valueTemp));
            anyTemp = joinedTemp;
        }

        int zeroTemp = EmitEmptyKeptOwnerPlace();
        int filledTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(filledTemp, anyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(filledTemp, skipLabel));
    }

    private bool IsClosureHandedOnBehindDeclinedCopy(GeneralRcOwnedSlot candidate)
        => candidate is { Loop: null, Predecessor: false }
            && Prune(candidate.Type) is TypeRef.TFun
            && IsPlainSlotBehindArenaResult(candidate);

    // The owned closures a return that hands `lists` over leaves a place for: the ones the whole
    // result's copy is made behind.
    private List<GeneralRcOwnedSlot> ClosuresFilledInBehindDeclinedCopy(TypeRef resultType, List<GeneralRcOwnedSlot> keptAtReturn, List<GeneralRcOwnedSlot> lists, bool inLoop)
    {
        if (!OwnedClosureBehindDeclinedCopyEnabled
            || !ClosureResultKeptOwnerEnabled
            || !SharedCaptureCopyDeclineEnabled
            || !ClosureResultCopyEnabled
            || Prune(resultType) is not TypeRef.TFun)
        {
            return [];
        }

        List<GeneralRcOwnedSlot> releasable = [.. _generalRcOwnedSlots.Except(keptAtReturn)];
        return [.. WholeResultCandidates(releasable, inLoop).Where(candidate => IsClosureHandedOnBehindDeclinedCopy(candidate) && !lists.Contains(candidate))];
    }

    private int EmitBagSlotForClosuresFilledInLater(List<GeneralRcOwnedSlot> lists, List<GeneralRcOwnedSlot> closures, bool returnsClosure)
    {
        int bagSlot = NewLocal();
        Emit(new IrInst.StoreLocal(bagSlot, EmitEmptyKeptOwnerPlace()));
        List<(GeneralRcOwnedSlot Owned, int Place)> places = [];
        for (int index = 0; index < closures.Count; index++)
        {
            places.Add((closures[index], lists.Count + index));
        }

        _closurePlacesInHandedBag = (_inst, bagSlot, places, [.. lists, .. closures], returnsClosure);
        return bagSlot;
    }

    // A function lowered again within one lowering hands over the bag of the contract its first
    // lowering made: a bag of closures alone, or one with places filled in later, has as many
    // places as that contract's.
    [System.Diagnostics.Conditional("DEBUG")]
    private void AssertBagAgreesWithContract(string label, KeptOwnerContract contract, int places, bool filledInLater)
    {
        if (filledInLater || _declinedCopyOwnerLabels.Contains(label))
        {
            int contractPlaces = Prune(contract.BagType) is TypeRef.TTuple tuple && places > 1 ? tuple.Elements.Count : 1;
            System.Diagnostics.Debug.Assert(contractPlaces == places, $"kept-owner bag of {label} has {places} places, its contract {contractPlaces}");
        }
    }

    private int EmitEmptyKeptOwnerPlace()
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        return zeroTemp;
    }

    // The owned closures handed on in a bag of their own when the result's copy is declined: none
    // when the return already handed kept owners over, or when the function's contract is another
    // hand-over's.
    private List<GeneralRcOwnedSlot> ClosuresHandedOnBehindDeclinedCopy(string label, List<GeneralRcOwnedSlot> closureCandidates)
    {
        if (!OwnedClosureBehindDeclinedCopyEnabled
            || !KeptOwnerHandOverEnabled
            || !ClosureResultKeptOwnerEnabled
            || !SharedCaptureCopyDeclineEnabled
            || _inCoroutineBody
            || ReferenceEquals(_keptOwnersHandedOverBody, _inst)
            || (_keptOwnerContracts.ContainsKey(label) && !_declinedCopyOwnerLabels.Contains(label)))
        {
            return [];
        }

        return [.. closureCandidates.Where(IsClosureHandedOnBehindDeclinedCopy)];
    }

    // The copy's hand-over, and where the copy was declined and freed the hand-on; control goes on
    // from there to the path of a result kept as it was, which follows.
    private void EmitClosureResultCopyOrHandOn(
        string label,
        int resultTemp,
        int resultSlot,
        TypeRef resultType,
        List<GeneralRcOwnedSlot> releasable,
        List<GeneralRcOwnedSlot> closureCandidates,
        string keepLabel,
        string doneLabel)
    {
        List<(GeneralRcOwnedSlot Owned, int Place)> places = _closurePlacesInHandedBag is { } handed && ReferenceEquals(handed.Body, _inst)
            ? [.. handed.Places.Where(place => closureCandidates.Contains(place.Owned))]
            : [];
        List<GeneralRcOwnedSlot> handedOn = places.Count > 0 ? [] : ClosuresHandedOnBehindDeclinedCopy(label, closureCandidates);
        if (places.Count == 0 && handedOn.Count == 0)
        {
            EmitClosureResultCopyHandOver(resultTemp, resultSlot, resultType, releasable, closureCandidates, keepLabel, doneLabel);
            return;
        }

        string declinedLabel = NewLabel("whole_result_closure_copy_declined");
        EmitJumpIfCallerAcceptsOwners(declinedLabel);
        EmitClosureResultCopyHandOver(resultTemp, resultSlot, resultType, releasable, closureCandidates, declinedLabel, doneLabel);
        Emit(new IrInst.Label(declinedLabel));
        if (places.Count > 0)
        {
            EmitFillClosurePlacesOrHandOn(label, resultType, places, keepLabel);
            return;
        }

        _ = _declinedCopyOwnerLabels.Add(label);
        EmitKeptOwnerBagHandOver(label, resultType, handedOn, returnsClosure: true);
    }

    // A caller that accepts owners behind the closure needs no copy of it: the closures are handed
    // on as they are behind a declined copy. The copy is only looked at itself, so one whose captured
    // closure was copied without that closure's own captures was kept, and outlived them
    // (`foldLeft(folder)(state)`; GRC_NO_HANDONBEFORECLOSURECOPY). The first word of the cell of a
    // call already answered, by the kept owners of the return, still holds the accept word.
    private void EmitJumpIfCallerAcceptsOwners(string handOnLabel)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_HANDONBEFORECLOSURECOPY") is not null)
        {
            return;
        }

        string copyLabel = NewLabel("whole_result_closure_copied");
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        int addressBitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(addressBitsTemp, TupleResultPartsMaskAddressBits));
        int cellTemp = NewTemp();
        Emit(new IrInst.AndInt(cellTemp, wordTemp, addressBitsTemp));
        EmitSkipUnlessPresent(cellTemp, copyLabel);
        int firstTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(firstTemp, cellTemp, 0));
        int acceptTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(acceptTemp, KeptOwnerAcceptWord));
        int acceptsTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(acceptsTemp, firstTemp, acceptTemp));
        Emit(new IrInst.JumpIfFalse(acceptsTemp, copyLabel));
        Emit(new IrInst.Jump(handOnLabel));
        Emit(new IrInst.Label(copyLabel));
    }

    // Into the bag handed over at the return when it held an owner; otherwise the bag is made here,
    // the slots of its other places being empty.
    private void EmitFillClosurePlacesOrHandOn(string label, TypeRef resultType, List<(GeneralRcOwnedSlot Owned, int Place)> places, string keepLabel)
    {
        (_, int bagSlot, _, List<GeneralRcOwnedSlot> allPlaces, bool returnsClosure) = _closurePlacesInHandedBag!.Value;
        if (!EmptyKeptOwnerBagSkipped)
        {
            EmitFillClosurePlacesInHandedBag(bagSlot, places, keepLabel);
            return;
        }

        string noBagLabel = NewLabel("kept_owner_bag_not_made");
        EmitFillClosurePlacesInHandedBag(bagSlot, places, noBagLabel);
        Emit(new IrInst.Jump(keepLabel));
        Emit(new IrInst.Label(noBagLabel));
        EmitKeptOwnerBagHandOver(label, resultType, allPlaces, returnsClosure);
    }

    private void EmitFillClosurePlacesInHandedBag(int bagSlot, List<(GeneralRcOwnedSlot Owned, int Place)> places, string keepLabel)
    {
        int bagTemp = NewTemp();
        Emit(new IrInst.LoadLocal(bagTemp, bagSlot));
        int zeroTemp = EmitEmptyKeptOwnerPlace();
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, bagTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, keepLabel));
        foreach ((GeneralRcOwnedSlot owned, int place) in places)
        {
            Emit(new IrInst.StoreMemOffset(bagTemp, place * 8, EmitHandedOwnerValue(owned)));
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        }
    }
}
