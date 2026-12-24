namespace Ashes.Semantics;

/// <summary>
/// The links a loop over closures could not release at a back edge. A loop that parks the closure
/// each iteration hands to a call (`match some(wrap(f)) with | Some(h) -> older(i - 1)(h)(f)`)
/// releases the previous link where the run-time comparison proves it dead; a link it hands on
/// under another parameter, skips every other step or stores in a list fails the comparison, and
/// the next iteration's save overwrote it unreleased. Such a link is moved onto a list beside the
/// loop instead, one cell per iteration, and settled at the return (GRC_NO_PARKEDCLOSURELINKS).
/// </summary>
public sealed partial class Lowering
{
    private static bool ParkedClosureLinksEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_PARKEDCLOSURELINKS") is null;

    // The list slot behind each parked closure predecessor, and the one just emitted for the
    // predecessor being registered.
    private readonly Dictionary<GeneralRcOwnedSlot, int> _parkedClosureLinkSlots = new(ReferenceEqualityComparer.Instance);
    private int _pendingParkedClosureLinkSlot = -1;

    // Before the predecessor slot is stored again: the back edge clears the slot when it releases the
    // link, so a link still there is moved onto the list.
    private void KeepUnreleasedParkedClosureLink(int predecessorSlot)
    {
        _pendingParkedClosureLinkSlot = -1;
        if (!ParkedClosureLinksEnabled || !GeneralRcEnabled || _inCoroutineBody || _tcoCtx is null)
        {
            return;
        }

        int listSlot = NewLocal();
        int linkTemp = NewTemp();
        Emit(new IrInst.LoadLocal(linkTemp, predecessorSlot));
        EmitOwnerListPush(linkTemp, listSlot);
        _pendingParkedClosureLinkSlot = listSlot;
    }

    private void NoteParkedClosureLinkSlot(GeneralRcOwnedSlot predecessor)
    {
        if (_pendingParkedClosureLinkSlot >= 0)
        {
            _parkedClosureLinkSlots[predecessor] = _pendingParkedClosureLinkSlot;
            _pendingParkedClosureLinkSlot = -1;
        }
    }

    // At the return, with the result final. A result that can hold no closure outlives no link. A
    // counted closure of an admitted type, or a counted list of them, owns every closure it reaches,
    // so the links are released behind it; a result that is one of the links takes that link's
    // reference over. Behind any other result (an arena closure borrows its captures) the links
    // stay unreleased.
    private void SettleParkedClosureLinksAtReturn(int resultTemp, TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        DecideClosureResultLinks(pruned);
        bool holdsClosure = TypeMayHoldClosure(pruned);
        if (holdsClosure && pruned is not TypeRef.TFun && !(pruned is TypeRef.TList && OwnsItsClosuresWhenCounted(pruned)))
        {
            KeepParkedClosureLinksBehindResult(resultTemp, pruned);
            return;
        }

        foreach (GeneralRcOwnedSlot predecessor in _generalRcOwnedSlots.Where(_parkedClosureLinkSlots.ContainsKey).ToList())
        {
            string keptLabel = NewLabel("parked_closure_links_kept");
            string releasedLabel = NewLabel("parked_closure_links_released");
            if (pruned is TypeRef.TList)
            {
                // The empty list holds nothing.
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                int anyTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(anyTemp, resultTemp, zeroTemp));
                Emit(new IrInst.JumpIfFalse(anyTemp, releasedLabel));
            }

            if (holdsClosure)
            {
                EmitSkipUnlessOwnsItsClosures(resultTemp, pruned, keptLabel);
            }

            Emit(new IrInst.Label(releasedLabel));
            EmitParkedClosureLinkReleases(_parkedClosureLinkSlots[predecessor], pruned is TypeRef.TFun ? resultTemp : -1);
            if (pruned is TypeRef.TList)
            {
                EmitGeneralRcOwnedSlotDrops([predecessor]);
            }

            if (pruned is TypeRef.TFun && HandsParkedLinksOverWithClosure)
            {
                string settledLabel = NewLabel("parked_closure_links_settled");
                ReleaseParkedSlotsBehindOwningClosure(predecessor, resultTemp);
                Emit(new IrInst.Jump(settledLabel));
                Emit(new IrInst.Label(keptLabel));
                EmitKeepParkedLinksBehindArenaClosure(predecessor, resultTemp, settledLabel);
                Emit(new IrInst.Label(settledLabel));
                continue;
            }

            Emit(new IrInst.Label(keptLabel));
        }
    }

    // Behind a counted closure that owns its captures the link parked last and the one before it,
    // still in their slots, are as dead as the list's: where the loop has another exit returning a
    // closure that borrows them, the return keeps those slots for that exit and released them on
    // none (GRC_NO_PARKEDSLOTSBEHINDOWNINGCLOSURE). A slot holding the result itself is left to it.
    private void ReleaseParkedSlotsBehindOwningClosure(GeneralRcOwnedSlot predecessor, int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_PARKEDSLOTSBEHINDOWNINGCLOSURE") is not null)
        {
            return;
        }

        foreach (int slot in new[] { predecessor.Slot, predecessor.Origin }.Where(slot => slot >= 0))
        {
            string skipLabel = NewLabel("parked_closure_slot_kept");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, slot));
            EmitSkipUnlessReferenceCounted(heldTemp, skipLabel);
            int otherTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(otherTemp, heldTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(otherTemp, skipLabel));
            Emit(new IrInst.RcDrop(heldTemp, "Function", RuntimeManaged: true));
            EmitClearSlot(slot);
            Emit(new IrInst.Label(skipLabel));
        }
    }

    private static bool HandsParkedLinksOverWithClosure
        => KeptOwnerHandOverEnabled
            && ClosureResultKeptOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_PARKEDLINKSWITHCLOSURE") is null;

    // An arena closure returned by a loop that chains closures over its calls' results
    // (`chain(i - 1)(given (x) -> both(pair(f)(same(g)))(x))`) borrows every link. The list goes to
    // the caller with it, as the owners behind any returned arena closure do, and so do the link
    // parked last and the last iteration's closure, which is no link yet: it is still in the slot the
    // next back edge would have saved. A counted closure is no arena value: it may be a link itself,
    // whose reference it takes over (GRC_NO_PARKEDLINKSWITHCLOSURE).
    private void EmitKeepParkedLinksBehindArenaClosure(GeneralRcOwnedSlot predecessor, int resultTemp, string settledLabel)
    {
        string arenaLabel = NewLabel("parked_closure_links_behind_arena_closure");
        EmitSkipUnlessReferenceCounted(resultTemp, arenaLabel);
        Emit(new IrInst.Jump(settledLabel));
        Emit(new IrInst.Label(arenaLabel));
        MoveClosureOntoParkedLinks(predecessor, predecessor.Slot);
        if (predecessor.Origin >= 0)
        {
            MoveClosureOntoParkedLinks(predecessor, predecessor.Origin);
        }

        RegisterParkedLinksBehindResult(predecessor, resultTemp);
    }

    // The list owns the closure from here on, so the slot it was in is emptied.
    private void MoveClosureOntoParkedLinks(GeneralRcOwnedSlot predecessor, int slot)
    {
        int closureTemp = NewTemp();
        Emit(new IrInst.LoadLocal(closureTemp, slot));
        EmitOwnerListPush(closureTemp, _parkedClosureLinkSlots[predecessor]);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(slot, zeroTemp));
    }

    private void RegisterParkedLinksBehindResult(GeneralRcOwnedSlot predecessor, int resultTemp)
        => _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            _parkedClosureLinkSlots[predecessor],
            new TypeRef.TList(Prune(predecessor.Type)),
            Loop: null,
            Branches: [],
            HandedOwnersOf: resultTemp));

    // A result holding closures of a declined type in an arena value (`keep(i - 1)(store(named(f)) ::
    // acc)`, `store` pairing the closure it is given) borrows any of the links, and its caller asks for
    // the owners behind it (BorrowsOwnersBehindDeclinedClosure). The list of links, the last one
    // parked included, is one of them: it is handed over with the others the function kept, and
    // released when the caller is done with the result (GRC_NO_PARKEDLINKSHANDOVER).
    private void KeepParkedClosureLinksBehindResult(int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_PARKEDLINKSHANDOVER") is not null
            || !KeptOwnerHandOverEnabled
            || !BorrowsOwnersBehindDeclinedClosure(resultType))
        {
            return;
        }

        foreach (GeneralRcOwnedSlot predecessor in _generalRcOwnedSlots.Where(_parkedClosureLinkSlots.ContainsKey).ToList())
        {
            int listSlot = _parkedClosureLinkSlots[predecessor];
            if (_generalRcOwnedSlots.Exists(owned => owned.Slot == listSlot))
            {
                continue;
            }

            int lastTemp = NewTemp();
            Emit(new IrInst.LoadLocal(lastTemp, predecessor.Slot));
            EmitOwnerListPush(lastTemp, listSlot);
            RegisterParkedLinksBehindResult(predecessor, resultTemp);
        }
    }

    // A counted list or tuple never points at an arena value, so every closure in it is counted, and
    // a counted closure of an admitted type owns its captures.
    private bool OwnsItsClosuresWhenCounted(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TList list => OwnsItsClosuresWhenCounted(list.Element),
            TypeRef.TTuple tuple => tuple.Elements.All(OwnsItsClosuresWhenCounted),
            TypeRef.TFun function => IsClosureDataAdmissible(function),
            TypeRef other => !TypeMayHoldClosure(other),
        };

    private void EmitSkipUnlessOwnsItsClosures(int resultTemp, TypeRef resultType, string skipLabel)
    {
        EmitSkipUnlessReferenceCounted(resultTemp, skipLabel);
        if (resultType is TypeRef.TFun)
        {
            int dropperTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(dropperTemp, resultTemp, 24));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int ownsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(ownsTemp, dropperTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(ownsTemp, skipLabel));
        }
    }

    // Releases the links newest first, so a link's release never cascades through the ones before
    // it. The first link that is `movedTemp` keeps its reference for the result.
    private void EmitParkedClosureLinkReleases(int listSlot, int movedTemp)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int movedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(movedSlot, zeroTemp));
        string nextLabel = NewLabel("parked_closure_link");
        string doneLabel = NewLabel("parked_closure_links_done");
        string releaseLabel = NewLabel("parked_closure_link_release");
        string cellLabel = NewLabel("parked_closure_link_cell");
        Emit(new IrInst.Label(nextLabel));
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, listSlot));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, cellTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int linkTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(linkTemp, cellTemp, 0));
        int restTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(restTemp, cellTemp, 8));
        Emit(new IrInst.StoreLocal(listSlot, restTemp));
        if (movedTemp >= 0)
        {
            int movedBeforeTemp = NewTemp();
            Emit(new IrInst.LoadLocal(movedBeforeTemp, movedSlot));
            int firstTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(firstTemp, movedBeforeTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(firstTemp, releaseLabel));
            int isResultTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(isResultTemp, linkTemp, movedTemp));
            Emit(new IrInst.JumpIfFalse(isResultTemp, releaseLabel));
            int oneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(oneTemp, 1));
            Emit(new IrInst.StoreLocal(movedSlot, oneTemp));
            Emit(new IrInst.Jump(cellLabel));
        }

        Emit(new IrInst.Label(releaseLabel));
        Emit(new IrInst.RcDrop(linkTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(cellLabel));
        Emit(new IrInst.RcDrop(cellTemp, "List", RuntimeManaged: true));
        Emit(new IrInst.Jump(nextLabel));
        Emit(new IrInst.Label(doneLabel));
    }
}
