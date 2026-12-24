namespace Ashes.Semantics;

/// <summary>
/// A loop's counted closure slot on a back edge that normalizes nothing: a successor that stays in
/// the arena (a wrapper, `given (u) -> a(u) + "."`) keeps the loop from resetting its arena and from
/// normalizing its successors, so neither counted back edge ran. The slot was overwritten with its
/// flag left as it was: the reference it held was released by no one, and an arena closure stored
/// under a set flag was released at the exit. Such an edge now does what a normalizing one does,
/// with the successor's ownership settled at run time. Each stored slot's successor owns a
/// reference when it is counted: the retain it was lowered with, the reference moved out of
/// another of the loop's counted closure slots that holds the same closure (a swap, a rotation),
/// or a retain taken here. An arena successor owns none. Every old reference no successor took is
/// then released when the parameters' owned slots found no successor able to borrow the closure,
/// and parked until the function returns otherwise, on a list placed at the loop's first
/// self-call, before any exit is lowered. Last, each flag says whether its successor owns a
/// reference. An edge handing the parameter on does not store the slot and is left alone
/// (BackEdgeLeavesClosureSlot). Under the general contract only: outside it the function has no
/// owned slots to park in (<c>GRC_NO_CLOSURESLOTBACKEDGEWITHOUTRESET</c>).
/// </summary>
public sealed partial class Lowering
{
    // The slot EmitOwnedClosureParameterBackEdge left its decision in for the back edge being
    // emitted (non-zero: no successor can borrow an old closure), or -1.
    private int _ownedClosureBackEdgeSafeSlot = -1;

    private readonly Dictionary<(TcoContext Loop, int Ordinal), int> _countedClosureSlotParks = [];

    private static bool ClosureSlotBackEdgeWithoutResetEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURESLOTBACKEDGEWITHOUTRESET") is null;

    // The counted back-edge paths establish successor ownership before releasing the iteration's
    // locals. Every other reset path releases them before deciding whether an arena reset can run.
    private void EmitBackEdgeDropsWithoutNormalizedSuccessors(PendingTcoReset info)
    {
        EmitClosureSlotBackEdgeWithoutReset(info);
        EmitDeferredTransferredRootDrops(info);
        EmitDeferredTcoBackEdgeOwnedDrops(info, successorsNormalized: false);
        EmitGeneralRcBackEdgeDrops(info, successorsNormalized: false);
    }

    private void PlaceCountedClosureSlotPark(TcoContext tco, int ordinal, TypeRef successorType)
    {
        if (ClosureSlotBackEdgeWithoutResetEnabled
            && !_countedClosureSlotParks.ContainsKey((tco, ordinal))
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

    private bool BackEdgeStoresCountedClosureSlot(PendingTcoReset info, int index)
        => _countedClosureSlotParks.ContainsKey((info.Tco, index))
            && info.RuntimeManagedClosureActiveSlots[index] >= 0
            && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc
            && Prune(info.ArgTypes[index]) is TypeRef.TFun
            && !BackEdgeLeavesSlot(info, index)
            && info.OldRuntimeParamTemps[index] >= 0
            && info.ArgTemps[index] >= 0;

    private void EmitClosureSlotBackEdgeWithoutReset(PendingTcoReset info)
    {
        int safeSlot = _ownedClosureBackEdgeSafeSlot;
        _ownedClosureBackEdgeSafeSlot = -1;
        if (!ClosureSlotBackEdgeWithoutResetEnabled || !GeneralRcEnabled || info.CoroutineLoop)
        {
            return;
        }

        List<int> stored = [.. Enumerable.Range(0, info.ArgTemps.Length).Where(index => BackEdgeStoresCountedClosureSlot(info, index))];
        if (stored.Count == 0)
        {
            return;
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int[] ownsSlots = [.. stored.Select(index => EmitSuccessorOwnsClosureReference(info, index, stored, zeroTemp, oneTemp))];
        foreach (int index in stored)
        {
            string keptLabel = NewLabel("closure_slot_old_reference_none");
            int activeTemp = NewTemp();
            Emit(new IrInst.LoadLocal(activeTemp, info.RuntimeManagedClosureActiveSlots[index]));
            Emit(new IrInst.JumpIfFalse(activeTemp, keptLabel));
            int parkSlot = _countedClosureSlotParks[(info.Tco, index)];
            if (safeSlot >= 0)
            {
                EmitReleaseOrParkClosureReference(info.OldRuntimeParamTemps[index], parkSlot, safeSlot);
            }
            else
            {
                EmitParkClosureReference(info.OldRuntimeParamTemps[index], parkSlot);
            }

            Emit(new IrInst.Label(keptLabel));
        }

        for (int position = 0; position < stored.Count; position++)
        {
            int ownsTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownsTemp, ownsSlots[position]));
            Emit(new IrInst.StoreLocal(info.RuntimeManagedClosureActiveSlots[stored[position]], ownsTemp));
        }
    }

    // A counted closure literal written as the successor (`go(i - 1)(given (k) -> own(k) + t)(f)`)
    // is made with one reference, which the slot takes. A retain beside it was released by no one,
    // one closure with what it captured a round (GRC_NO_CLOSURESLOTLITERALREFERENCE).
    private bool IsCountedLiteralOnlyTheSuccessorHolds(int successorTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURESLOTLITERALREFERENCE") is null
            && DefinitionOf(successorTemp) is IrInst.MakeClosure { RuntimeManaged: true }
            && !StoredIntoOwnedSlot(successorTemp);

    // A closure literal under a `let` or in one arm of the successor (`go(i - 1)(let x = f(i) in let
    // s = f(x) in given (k) -> s)(f)`) waits in a slot of its own (KeepClosuresBroughtBySuccessorArms)
    // with the reference it was made with. A parameter with a counted slot takes it here: retained
    // instead, the closure was left behind, one a round (GRC_NO_BROUGHTCLOSUREINCOUNTEDSLOT).
    private void EmitTakeClosureBroughtBySuccessorArm(TcoContext tco, int successorTemp, int zeroTemp, string doneLabel)
    {
        int broughtSlot = Environment.GetEnvironmentVariable("GRC_NO_BROUGHTCLOSUREINCOUNTEDSLOT") is null
            ? ClosureBroughtBySuccessorArms(tco, SuccessorBeforeItsCopyOverReplacedParameter(successorTemp))
            : -1;
        if (broughtSlot < 0)
        {
            return;
        }

        string notBroughtLabel = NewLabel("closure_slot_successor_not_brought");
        int broughtTemp = NewTemp();
        Emit(new IrInst.LoadLocal(broughtTemp, broughtSlot));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, broughtTemp, successorTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, notBroughtLabel));
        Emit(new IrInst.StoreLocal(broughtSlot, zeroTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(notBroughtLabel));
    }

    // A slot holding whether the successor of `index` owns a reference. A counted successor not
    // lowered with a retain takes the reference of a stored slot holding the same closure, whose
    // flag is cleared so that it is not released as an old one, or a retain of its own.
    private int EmitSuccessorOwnsClosureReference(PendingTcoReset info, int index, List<int> stored, int zeroTemp, int oneTemp)
    {
        int ownsSlot = NewLocal();
        int successorTemp = info.ArgTemps[index];
        if (DefinitionOf(successorTemp) is IrInst.RcDup { RuntimeManaged: true } || IsCountedLiteralOnlyTheSuccessorHolds(successorTemp))
        {
            Emit(new IrInst.StoreLocal(ownsSlot, oneTemp));
            return ownsSlot;
        }

        if (SuccessorBringsItsOwnClosureReference(successorTemp))
        {
            // A call's result: counted with the reference it was returned with, or in the arena.
            string arenaLabel = NewLabel("closure_slot_successor_call_result_done");
            Emit(new IrInst.StoreLocal(ownsSlot, zeroTemp));
            EmitSkipUnlessReferenceCounted(successorTemp, arenaLabel);
            Emit(new IrInst.StoreLocal(ownsSlot, oneTemp));
            Emit(new IrInst.Label(arenaLabel));
            return ownsSlot;
        }

        string doneLabel = NewLabel("closure_slot_successor_owner_done");
        Emit(new IrInst.StoreLocal(ownsSlot, zeroTemp));
        EmitSkipUnlessReferenceCounted(successorTemp, doneLabel);
        Emit(new IrInst.StoreLocal(ownsSlot, oneTemp));
        EmitTakeClosureBroughtBySuccessorArm(info.Tco, successorTemp, zeroTemp, doneLabel);
        foreach (int source in stored)
        {
            string nextLabel = NewLabel("closure_slot_successor_other_slot");
            int activeSlot = info.RuntimeManagedClosureActiveSlots[source];
            int activeTemp = NewTemp();
            Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
            Emit(new IrInst.JumpIfFalse(activeTemp, nextLabel));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, info.OldRuntimeParamTemps[source], successorTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
            Emit(new IrInst.StoreLocal(activeSlot, zeroTemp));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        EmitJumpWhenStageCopyMadeForSuccessor(successorTemp, doneLabel);
        Emit(new IrInst.RcDup(NewTemp(), successorTemp, RuntimeManaged: true));
        Emit(new IrInst.Label(doneLabel));
        return ownsSlot;
    }
}
