namespace Ashes.Semantics;

// A function whose result is a user type of counted fields beside a closure, returning an arena
// value that is none of the values it owns
// (`let pair = (mk(n), mk(n + 1)) in app(given (v) -> match pair with | (a, _) -> a)`, `mk(n)` an
// arena cell whose owners came in a bag and `mk(n + 1)` a counted value in a slot). The bags it
// received go to the caller that asks, but the counted value stayed in its slot: the arena result
// may hold a part of it, so it can not be released there, and nobody else was given it. The bag
// handed over gets an empty place for each such slot, and where the result is kept as it was, in
// the arena, every one of them still holding a counted value that is not the result itself is
// moved into its place and the slot cleared. A caller that did not ask gets no bag, and the slots
// stay as they were (GRC_NO_OWNEDVALUEBEHINDKEPTARENARESULT).
public sealed partial class Lowering
{
    private static bool OwnedValueBehindKeptArenaResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDVALUEBEHINDKEPTARENARESULT") is null;

    private bool IsValueFilledInBehindKeptArenaResult(GeneralRcOwnedSlot candidate)
        => candidate is { Loop: null, Predecessor: false, KeptOf: < 0, HandedOwnersOf: < 0 }
            && Prune(candidate.Type) is not TypeRef.TFun
            && !HoldsInlineValueOnly(candidate.Type);

    // The owned values a return that hands `lists` over leaves a place for: the ones the result
    // may be, or may hold a part of.
    private List<GeneralRcOwnedSlot> ValuesFilledInBehindKeptArenaResult(TypeRef resultType, List<GeneralRcOwnedSlot> keptAtReturn, List<GeneralRcOwnedSlot> lists, bool inLoop)
    {
        if (!OwnedValueBehindKeptArenaResultEnabled
            || !UnifiedKeptOwnersEnabled
            || _keptOwnerHandOverResultTemp < 0
            || Prune(resultType) is not TypeRef.TNamedType
            || !IsMixedHolderResult(resultType))
        {
            return [];
        }

        List<GeneralRcOwnedSlot> releasable = [.. _generalRcOwnedSlots.Except(keptAtReturn)];
        return [.. WholeResultCandidates(releasable, inLoop).Where(candidate => IsValueFilledInBehindKeptArenaResult(candidate) && !lists.Contains(candidate))];
    }

    // The type of a place filled in later: a closure as it is handed over, a value in a list of
    // one cell, so that a place never filled is the empty list.
    private TypeRef FilledInLaterPlaceType(GeneralRcOwnedSlot owned)
        => Prune(owned.Type) is TypeRef.TFun ? HandedOwnerType(owned) : new TypeRef.TList(owned.Type);

    // Where the whole result is kept as it was: the candidates with a place in the bag handed over
    // move into it.
    private void EmitFillValuePlacesBehindKeptArenaResult(int resultTemp, List<GeneralRcOwnedSlot> candidates)
    {
        if (_closurePlacesInHandedBag is not { } handed || !ReferenceEquals(handed.Body, _inst))
        {
            return;
        }

        List<(GeneralRcOwnedSlot Owned, int Place)> places = [.. handed.Places.Where(place => Prune(place.Owned.Type) is not TypeRef.TFun && candidates.Contains(place.Owned))];
        if (places.Count == 0)
        {
            return;
        }

        string doneLabel = NewLabel("kept_arena_result_owners_done");
        int bagTemp = NewTemp();
        Emit(new IrInst.LoadLocal(bagTemp, handed.BagSlot));
        int zeroTemp = EmitEmptyKeptOwnerPlace();
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, bagTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, doneLabel));
        foreach ((GeneralRcOwnedSlot owned, int place) in places)
        {
            string keptLabel = NewLabel("kept_arena_result_owner_stays");
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, valueTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, keptLabel));
            EmitSkipUnlessPresent(valueTemp, keptLabel);
            EmitSkipUnlessReferenceCounted(valueTemp, keptLabel);
            int cellTemp = NewTemp();
            Emit(new IrInst.Alloc(cellTemp, 16, RuntimeManaged: true));
            Emit(new IrInst.StoreMemOffset(cellTemp, 0, valueTemp));
            Emit(new IrInst.StoreMemOffset(cellTemp, 8, zeroTemp));
            Emit(new IrInst.StoreMemOffset(bagTemp, place * 8, cellTemp));
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            Emit(new IrInst.Label(keptLabel));
        }

        Emit(new IrInst.Label(doneLabel));
    }
}
