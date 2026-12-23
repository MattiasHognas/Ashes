namespace Ashes.Semantics;

/// <summary>
/// A loop's counted closure slot whose successor took a reference of its own (`next = mk(xs)`
/// handed on) beside a successor that keeps the loop from resetting its arena and from normalizing
/// its successors (an arena wrapper, `given (u) -> a(u) + "."`). Neither counted back edge ran, so
/// the slot was overwritten and the reference it held, the loop's entry reference or an earlier
/// successor's, was released by no one: one closure a round, with everything it captured. The
/// slot's old reference now follows the reference the parameter's owned slot keeps for the same
/// value: released when no successor can borrow the closure, parked on the parameter's list until
/// the function returns otherwise. The owned slot stays the one record of whether a successor
/// borrows; this rule only adds the slot's own reference to what that record decides
/// (<c>GRC_NO_CLOSURESLOTPREDECESSORWITHOUTRESET</c>).
/// </summary>
public sealed partial class Lowering
{
    // The slot EmitOwnedClosureParameterBackEdge left its decision in for the back edge being
    // emitted (non-zero: no successor can borrow an old closure), or -1.
    private int _ownedClosureBackEdgeSafeSlot = -1;

    // The counted back-edge paths establish successor ownership before releasing the iteration's
    // locals. Every other reset path releases them before deciding whether an arena reset can run.
    private void EmitBackEdgeDropsWithoutNormalizedSuccessors(PendingTcoReset info)
    {
        EmitClosureSlotPredecessorsWithoutReset(info);
        EmitClosureSlotPredecessorsBehindArenaSuccessors(info);
        EmitDeferredTransferredRootDrops(info);
        EmitDeferredTcoBackEdgeOwnedDrops(info, successorsNormalized: false);
        EmitGeneralRcBackEdgeDrops(info, successorsNormalized: false);
    }

    // On the same back edge an arena closure (`next = given (k) -> k + "n"`, capturing nothing)
    // went into the counted slot as it was while the slot's flag still said it owned its closure:
    // the loop's exit released the arena closure and the reference the slot had held was lost. The
    // slot's old reference goes onto a list the function keeps until it returns, since a wrapper
    // may hold the old closure bare, and the flag is cleared for the arena closure, tested at run
    // time (GRC_NO_CLOSURESLOTARENASUCCESSORWITHOUTRESET).
    private readonly Dictionary<(TcoContext Loop, int Ordinal), int> _countedClosureSlotParks = [];

    private static bool ClosureSlotArenaSuccessorWithoutResetEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURESLOTARENASUCCESSORWITHOUTRESET") is null;

    // The list is placed at the loop's first self-call, before any exit is lowered, for a position
    // that is a counted closure slot by then.
    private void PlaceCountedClosureSlotPark(TcoContext tco, int ordinal, TypeRef successorType)
    {
        if (ClosureSlotArenaSuccessorWithoutResetEnabled
            && tco.IsRuntimeManagedClosureSlot(tco.ParamSlots[ordinal])
            && Prune(successorType) is TypeRef.TFun function
            && IsOwnedClosureParameterType(function))
        {
            int parkSlot = NewLocal();
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(parkSlot, new TypeRef.TList(function), Loop: null, Branches: []));
            _countedClosureSlotParks[(tco, ordinal)] = parkSlot;
        }
    }

    // A result read out of any of the loop's parameters may be a wrapper holding a parked closure.
    private void AddCountedClosureSlotParksOfReachedParameters(HashSet<int> reached)
    {
        foreach (((TcoContext loop, _), int parkSlot) in _countedClosureSlotParks)
        {
            if (loop.ParamSlots.Exists(reached.Contains))
            {
                reached.Add(parkSlot);
            }
        }
    }

    private void EmitClosureSlotPredecessorsBehindArenaSuccessors(PendingTcoReset info)
    {
        for (int index = 0; index < info.ArgTemps.Length; index++)
        {
            if (!_countedClosureSlotParks.TryGetValue((info.Tco, index), out int parkSlot)
                || info.CoroutineLoop
                || info.RuntimeManagedClosureActiveSlots[index] < 0
                || info.ParamPlacements[index]?.Representation != TcoPlacementRepresentation.RuntimeRc
                || Prune(info.ArgTypes[index]) is not TypeRef.TFun
                || BackEdgeLeavesSlot(info, index)
                || info.OldRuntimeParamTemps[index] < 0
                || info.ArgTemps[index] < 0
                || DefinitionOf(info.ArgTemps[index]) is IrInst.RcDup)
            {
                continue;
            }

            int activeSlot = info.RuntimeManagedClosureActiveSlots[index];
            string doneLabel = NewLabel("closure_slot_arena_successor_done");
            string arenaLabel = NewLabel("closure_slot_arena_successor");
            EmitSkipUnlessPresent(info.ArgTemps[index], doneLabel);
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, info.ArgTemps[index]));
            Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(arenaLabel));
            int activeTemp = NewTemp();
            Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
            Emit(new IrInst.JumpIfFalse(activeTemp, doneLabel));
            EmitParkClosureReference(info.OldRuntimeParamTemps[index], parkSlot);
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(activeSlot, zeroTemp));
            Emit(new IrInst.Label(doneLabel));
        }
    }

    private void EmitClosureSlotPredecessorsWithoutReset(PendingTcoReset info)
    {
        int safeSlot = _ownedClosureBackEdgeSafeSlot;
        _ownedClosureBackEdgeSafeSlot = -1;
        if (safeSlot < 0
            || Environment.GetEnvironmentVariable("GRC_NO_CLOSURESLOTPREDECESSORWITHOUTRESET") is not null
            || !_ownedClosureLoopParameters.TryGetValue(info.Tco, out List<OwnedClosureParameter>? placed))
        {
            return;
        }

        foreach (OwnedClosureParameter parameter in placed)
        {
            int index = parameter.Ordinal;
            if (index >= info.ArgTemps.Length
                || info.RuntimeManagedClosureActiveSlots[index] < 0
                || info.ParamPlacements[index]?.Representation != TcoPlacementRepresentation.RuntimeRc
                || Prune(info.ArgTypes[index]) is not TypeRef.TFun
                || BackEdgeLeavesSlot(info, index)
                || info.OldRuntimeParamTemps[index] < 0
                || DefinitionOf(info.ArgTemps[index]) is not IrInst.RcDup { RuntimeManaged: true })
            {
                continue;
            }

            int activeSlot = info.RuntimeManagedClosureActiveSlots[index];
            string inactiveLabel = NewLabel("closure_slot_predecessor_inactive");
            int activeTemp = NewTemp();
            Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
            Emit(new IrInst.JumpIfFalse(activeTemp, inactiveLabel));
            EmitReleaseOrParkClosureReference(info.OldRuntimeParamTemps[index], parameter.ParkSlot, safeSlot);
            Emit(new IrInst.Label(inactiveLabel));
            int oneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(oneTemp, 1));
            Emit(new IrInst.StoreLocal(activeSlot, oneTemp));
        }
    }
}
