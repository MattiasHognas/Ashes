namespace Ashes.Semantics;

/// <summary>
/// A loop's closure parameter that stays in the arena, with a reference of its own beside it. The
/// counted closure a call handed over for the parameter was kept in the call's slot and one
/// predecessor slot; a closure living on for more than one iteration, in another parameter or in
/// the parameter itself, left both slots before it died and was held by no one. Each such
/// parameter has a slot for the reference to its current value. At the back edge every successor
/// takes its reference first: moved out of the slot that holds the value (a call's, or another
/// parameter's), or retained when the value is counted. The old value's reference is then released
/// when no successor can borrow it: every successor that may hold a closure is counted, and a
/// counted closure owns what it captured. Otherwise the reference goes onto a list the function
/// keeps until it returns (<c>GRC_NO_OWNEDCLOSURELOOPPARAMETER</c>). Not in a coroutine body. A
/// program with capabilities is lowered with the contract on only when no handle leaves a post or
/// every post owns what it captures, so a pending post holds its own reference to a closure the
/// back edge releases (<c>GRC_NO_CLOSUREPARAMETERBACKEDGEBESIDECAPABILITY</c> leaves the back edge
/// out of every program with a capability, as before).
/// </summary>
public sealed partial class Lowering
{
    private bool LeavesClosureParameterBackEdgeOut =>
        CapabilityGlobalCount != 0
        && !RuleSwitches.CLOSUREPARAMETERBACKEDGEBESIDECAPABILITY;

    private static bool OwnedClosureLoopParameterEnabled =>
        SharedCaptureCopyDeclineEnabled
        && RuleSwitches.OWNEDCLOSURELOOPPARAMETER;

    private readonly record struct OwnedClosureParameter(int Ordinal, int ParamSlot, int OwnedSlot, int ParkSlot);

    private readonly Dictionary<TcoContext, List<OwnedClosureParameter>> _ownedClosureLoopParameters = [];

    // At the loop's first self-call, where the successors' types are known: the slots of each
    // parameter whose type is a closed function type admitted to counted data. A local is empty
    // until it is stored, so the slots are until a back edge fills them.
    private void PlaceOwnedClosureLoopParameters(TcoContext tco, TypeRef[] successorTypes)
    {
        if (!OwnedClosureLoopParameterEnabled || !GeneralRcEnabled || _inCoroutineBody || _ownedClosureLoopParameters.ContainsKey(tco))
        {
            return;
        }

        List<OwnedClosureParameter> placed = [];
        for (int ordinal = 0; ordinal < tco.ParamSlots.Count && ordinal < successorTypes.Length; ordinal++)
        {
            int slot = tco.ParamSlots[ordinal];
            PlaceCountedClosureSlotPark(tco, ordinal, successorTypes[ordinal]);
            if (tco.IsRuntimeManagedClosureSlot(slot)
                || IsClosurePositionBeingPlacedCounted(tco, ordinal)
                || Prune(successorTypes[ordinal]) is not TypeRef.TFun function
                || !IsOwnedClosureParameterType(function))
            {
                continue;
            }

            int ownedSlot = NewLocal();
            int parkSlot = NewLocal();
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(ownedSlot, function, Loop: null, Branches: []));
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(parkSlot, new TypeRef.TList(function), Loop: null, Branches: [], KeptOf: ownedSlot));
            placed.Add(new OwnedClosureParameter(ordinal, slot, ownedSlot, parkSlot));
        }

        if (placed.Count > 0)
        {
            _ownedClosureLoopParameters[tco] = placed;
        }
    }

    // A position rebuilt as a fresh closure on every self-call that is promoted to a counted slot once
    // the body is lowered is owned by that placement: its one producer allocates counted and its
    // predecessor is released at the back edge (GRC_NO_OWNEDCLOSUREPARAMETERYIELDSTOPLACEMENT).
    private bool IsClosurePositionBeingPlacedCounted(TcoContext tco, int ordinal)
        => RuleSwitches.OWNEDCLOSUREPARAMETERYIELDSTOPLACEMENT
            && tco.ParamFacts.TryGetValue(tco.ParamSlots[ordinal], out TcoParamStaticFacts? facts)
            && facts.FreshClosureRebuild
            && ClosurePositionPromotedAfterBody(tco, ordinal);

    private bool IsOwnedClosureParameterType(TypeRef.TFun function)
        => !HasFreeTypeVariables(function) && !ContainsUnresolvedLayoutType(function, []);

    // A let's counted closure named as the successor of such a parameter (`let next = mk(3) in
    // go(i - 1)(next)`) is not moved into the parameter: the parameter stays an arena-kept word that
    // releases nothing, and the slot beside it takes a reference of its own at the back edge. The let
    // releases its reference there as any let does; moved, it was left to nobody
    // (GRC_NO_OWNEDCLOSUREPARAMETERLETSUCCESSOR).
    private bool OwnedClosureParameterTakesItsOwnReference(TcoContext tco, int ordinal, OwnershipInfo owner)
        => RuleSwitches.OWNEDCLOSUREPARAMETERLETSUCCESSOR
            && owner.RuntimeManaged
            && IsFunctionOwnership(owner)
            && _ownedClosureLoopParameters.TryGetValue(tco, out List<OwnedClosureParameter>? placed)
            && placed.Exists(parameter => parameter.Ordinal == ordinal);

    // A result read out of a parameter reaches the reference kept for it.
    private void AddOwnedClosureParameterSlotsOfReachedParameters(HashSet<int> reached)
    {
        foreach (List<OwnedClosureParameter> parameters in _ownedClosureLoopParameters.Values)
        {
            foreach (OwnedClosureParameter parameter in parameters.Where(parameter => reached.Contains(parameter.ParamSlot)))
            {
                reached.Add(parameter.OwnedSlot);
            }
        }

        AddCountedClosureSlotParksOfReachedParameters(reached);
    }

    private void EmitOwnedClosureParameterBackEdge(PendingTcoReset info)
    {
        _ownedClosureBackEdgeSafeSlot = -1;
        if (!_ownedClosureLoopParameters.TryGetValue(info.Tco, out List<OwnedClosureParameter>? placed) || LeavesClosureParameterBackEdgeOut)
        {
            return;
        }

        List<OwnedClosureParameter> parameters = [.. placed.Where(parameter =>
            parameter.Ordinal < info.ArgTemps.Length
            && Prune(info.ArgTypes[parameter.Ordinal]) is TypeRef.TFun function
            && IsOwnedClosureParameterType(function))];
        if (parameters.Count == 0)
        {
            return;
        }

        List<int> sources = [.. OwnedClosureSlotsOfTheIteration(), .. placed.Select(parameter => parameter.OwnedSlot)];
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int[] takenSlots = [.. parameters.Select(_ => NewLocal())];
        for (int index = 0; index < parameters.Count; index++)
        {
            // A reference the successor brings belongs to the position's counted closure slot
            // where it has one.
            bool onlySlot = !BackEdgeHasCountedClosureSlot(info, parameters[index].Ordinal);
            bool bringsReference = onlySlot
                && SuccessorBringsItsOwnClosureReference(SuccessorBeforeItsCopyOverReplacedParameter(info.ArgTemps[parameters[index].Ordinal]))
                && !SuccessorMayBeClosureOfReplacedParameter(info.ArgTemps[parameters[index].Ordinal]);
            int handedBackSlot = bringsReference ? EmitCallHandedClosureBack(info, parameters[index], placed) : -1;
            int broughtSlot = onlySlot ? ClosureBroughtBySuccessorArms(info.Tco, SuccessorBeforeItsCopyOverReplacedParameter(info.ArgTemps[parameters[index].Ordinal])) : -1;
            List<int> heldBy = broughtSlot >= 0 ? [.. sources, broughtSlot] : sources;
            EmitTakeSuccessorClosureReference(info.ArgTemps[parameters[index].Ordinal], heldBy, takenSlots[index], zeroTemp, bringsReference, onlySlot, handedBackSlot);
        }

        int safeSlot = NewLocal();
        Emit(new IrInst.StoreLocal(safeSlot, oneTemp));
        for (int index = 0; index < info.ArgTemps.Length; index++)
        {
            EmitSuccessorMayBorrowCheck(info, index, parameters, safeSlot, zeroTemp);
        }

        bool coroutineParks = RuleSwitches.COROUTINELOOPPARKREPLACEDCLOSURE && _usesAsync;
        foreach (OwnedClosureParameter parameter in placed)
        {
            EmitReleaseOrParkOldClosureParameter(parameter, safeSlot, coroutineParks);
        }

        _ownedClosureBackEdgeSafeSlot = safeSlot;

        for (int index = 0; index < parameters.Count; index++)
        {
            int takenTemp = NewTemp();
            Emit(new IrInst.LoadLocal(takenTemp, takenSlots[index]));
            Emit(new IrInst.StoreLocal(parameters[index].OwnedSlot, takenTemp));
        }
    }

    // The iteration's plain owned slots of a function type: each holds one reference to its value.
    private List<int> OwnedClosureSlotsOfTheIteration()
    {
        List<GeneralRcOwnedSlot> captured = _generalRcBackEdgeSlots.GetValueOrDefault(_generalRcBackEdgeId, []);
        return [.. captured
            .Where(owned => owned is { Predecessor: false, HandedOverParts: false, PartDuplicate: false, AliasTemp: < 0, KeptOf: < 0, HandedOwnersOf: < 0 }
                && Prune(owned.Type) is TypeRef.TFun
                && !captured.Exists(other => other.KeptOf == owned.Slot))
            .Select(owned => owned.Slot)];
    }

    // The successor's reference into `takenSlot`: moved out of the source slot holding the value,
    // or a new one when the value is counted; none for an arena closure.
    // A successor that brings a reference no slot holds, when it is counted: the retain it was
    // lowered with (`next = mk(xs)` handed on, the let's own reference released beside it), or the
    // reference a call returned it with (`go(i - 1)(mk(xs))`). A call result some owned slot may
    // keep is not taken for one. A parameter kept in the arena has no other owner for that
    // reference, so its owned slot takes it as it is; a second retain was released by no one, one
    // closure a round (GRC_NO_SUCCESSORBRINGSCLOSUREREFERENCE).
    private bool SuccessorBringsItsOwnClosureReference(int successorTemp)
        => RuleSwitches.SUCCESSORBRINGSCLOSUREREFERENCE
            && DefinitionOf(successorTemp) switch
            {
                IrInst.RcDup { RuntimeManaged: true } => true,
                IrInst.CallKnown or IrInst.CallClosure => !_handedOverClosureResultSlots.Keys.Any(key => key.Temp == successorTemp),
                IrInst.MakeClosure { RuntimeManaged: true } => SuccessorMadeClosureReferenceEnabled && !StoredIntoOwnedSlot(successorTemp),
                _ => false,
            };

    // A counted closure made where it is handed on (`pong(i + 1)(n)(let a = size(st(Unit)) in given
    // (u) -> x(Unit) + a)`) has the reference it was made with, and no slot holds it
    // (GRC_NO_SUCCESSORMADECLOSUREREFERENCE).
    private static bool SuccessorMadeClosureReferenceEnabled
        => RuleSwitches.SUCCESSORMADECLOSUREREFERENCE;

    private static bool BackEdgeHasCountedClosureSlot(PendingTcoReset info, int index)
        => info.RuntimeManagedClosureActiveSlots[index] >= 0
            && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc;

    private void EmitTakeSuccessorClosureReference(int successorTemp, List<int> sources, int takenSlot, int zeroTemp, bool bringsReference, bool onlySlot, int handedBackSlot)
    {
        Emit(new IrInst.StoreLocal(takenSlot, zeroTemp));
        string doneLabel = NewLabel("owned_closure_parameter_taken");
        EmitSkipUnlessReferenceCounted(successorTemp, doneLabel);
        EmitTakeCopyOfSuccessorClosureOverReplacedParameter(successorTemp, takenSlot, doneLabel);
        foreach (int source in sources)
        {
            string nextLabel = NewLabel("owned_closure_parameter_other_slot");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, source));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, successorTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
            Emit(new IrInst.StoreLocal(source, zeroTemp));
            Emit(new IrInst.StoreLocal(takenSlot, successorTemp));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        int retainedTemp = successorTemp;
        if (!bringsReference)
        {
            if (onlySlot)
            {
                Emit(new IrInst.StoreLocal(takenSlot, successorTemp));
                // The counted copy of a stage closure is known by the temp it was read into, which a
                // successor copied over a replaced parameter or a round's value stands in front of.
                EmitJumpWhenStageCopyMadeForSuccessor(SuccessorBeforeItsCopyOverReplacedParameter(successorTemp), doneLabel);
            }

            retainedTemp = NewTemp();
            Emit(new IrInst.RcDup(retainedTemp, successorTemp, RuntimeManaged: true));
        }
        else if (handedBackSlot >= 0)
        {
            EmitRetainOfClosureHandedBack(successorTemp, handedBackSlot);
        }

        Emit(new IrInst.StoreLocal(takenSlot, retainedTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    // Clears `safeSlot` when the successor may hold a closure parameter's old value without a
    // reference: an arena closure with captures, a counted closure sharing its captures, an arena
    // cell of a type that can hold such a closure, or a value of a type not yet known.
    private void EmitSuccessorMayBorrowCheck(PendingTcoReset info, int index, List<OwnedClosureParameter> parameters, int safeSlot, int zeroTemp)
    {
        TypeRef type = Prune(info.ArgTypes[index]);
        if (CanArenaReset(type)
            || type is TypeRef.TStr
            || parameters.TrueForAll(parameter => !ResultTypeMayHoldPartOf(type, Prune(info.ArgTypes[parameter.Ordinal]))))
        {
            return;
        }

        int successorTemp = info.ArgTemps[index];
        if (type is not (TypeRef.TFun or TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType))
        {
            Emit(new IrInst.StoreLocal(safeSlot, zeroTemp));
            return;
        }

        string safeLabel = NewLabel("owned_closure_parameter_successor_owns");
        string unsafeLabel = NewLabel("owned_closure_parameter_successor_borrows");
        EmitSkipUnlessPresent(successorTemp, safeLabel);
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, successorTemp));
        if (type is not TypeRef.TFun)
        {
            Emit(new IrInst.JumpIfFalse(countedTemp, unsafeLabel));
            Emit(new IrInst.Jump(safeLabel));
        }
        else
        {
            int packedTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(packedTemp, successorTemp, 16));
            int maskTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(maskTemp, ClosureEnvironmentSizeMask));
            int sizeTemp = NewTemp();
            Emit(new IrInst.AndInt(sizeTemp, packedTemp, maskTemp));
            EmitSkipUnlessPresent(sizeTemp, safeLabel);
            Emit(new IrInst.JumpIfFalse(countedTemp, unsafeLabel));
            int dropperTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(dropperTemp, successorTemp, 24));
            EmitSkipUnlessPresent(dropperTemp, unsafeLabel);
            Emit(new IrInst.Jump(safeLabel));
        }

        Emit(new IrInst.Label(unsafeLabel));
        Emit(new IrInst.StoreLocal(safeSlot, zeroTemp));
        Emit(new IrInst.Label(safeLabel));
    }

    // The reference to the parameter's old value, unless a successor took it. A coroutine loop keeps
    // it on the park list rather than releasing it: the round's bindings (a match arm's extracted
    // value) still name the cell after this point, and a release would free it under their cleanup
    // reads; the bounded-round machinery gives a parked reference back when no round can reach it
    // any more (GRC_NO_COROUTINELOOPPARKREPLACEDCLOSURE). Otherwise the reference is released when
    // no successor can borrow the value and parked when one can.
    private void EmitReleaseOrParkOldClosureParameter(OwnedClosureParameter parameter, int safeSlot, bool coroutineParks)
    {
        string doneLabel = NewLabel("owned_closure_parameter_old_done");
        int oldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(oldTemp, parameter.OwnedSlot));
        EmitSkipUnlessPresent(oldTemp, doneLabel);
        if (coroutineParks)
        {
            EmitParkClosureReference(oldTemp, parameter.ParkSlot);
        }
        else
        {
            EmitReleaseOrParkClosureReference(oldTemp, parameter.ParkSlot, safeSlot);
        }

        Emit(new IrInst.Label(doneLabel));
    }

    // One reference to a closure: released when `safeSlot` is set, pushed onto the list in
    // `parkSlot` otherwise.
    private void EmitReleaseOrParkClosureReference(int closureTemp, int parkSlot, int safeSlot)
    {
        string doneLabel = NewLabel("owned_closure_parameter_reference_done");
        string parkLabel = NewLabel("owned_closure_parameter_old_kept");
        int safeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(safeTemp, safeSlot));
        Emit(new IrInst.JumpIfFalse(safeTemp, parkLabel));
        Emit(new IrInst.RcDrop(closureTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(parkLabel));
        EmitParkClosureReference(closureTemp, parkSlot);
        Emit(new IrInst.Label(doneLabel));
    }

    private void EmitParkClosureReference(int closureTemp, int parkSlot)
    {
        int previousTemp = NewTemp();
        Emit(new IrInst.LoadLocal(previousTemp, parkSlot));
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, closureTemp));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, previousTemp));
        Emit(new IrInst.StoreLocal(parkSlot, cellTemp));
    }
}
