namespace Ashes.Semantics;

// A loop parameter that stays in the arena (a list a constructor of a type holding a declined
// closure stores: `loop(i + 1)(churn(2)([]))(Cell(prev))`) releases nothing, and the arena cell
// storing it takes no reference. A call result handed to it at the self call is reference counted
// and new, so nobody released it: one value leaked for each round. At the self call a second
// reference to such a result goes onto the list the function releases when the loop returns, or
// hands to its caller with a result that reaches it, and the back edge releases the round's own
// reference. The value stays where the call put it, so a call that builds onto the parameter
// (`grow(prev)(i)`) is handed a counted list and copies nothing: one list cell for each round
// (GRC_NO_FRESHCALLRESULTFORARENAPARAMETER).
public sealed partial class Lowering
{
    private readonly HashSet<(List<IrInst> Body, int Slot)> _parkedSuccessorLists = [];

    // `let more = grow(prev)(i) in viewOnly(i + 1)(n)(more)(Cell(more))`: the loop returns the arena cell
    // over the let the parameter before it was given as well, and the parked references could not be
    // told apart from what the result reaches. They were left out of what stands behind a value of a
    // closure and counted fields, and nobody got them. Each is one the list took for itself, so they
    // go to the caller that asks with the other owners (GRC_NO_PARKEDSUCCESSORLISTHANDED).
    private bool IsParkedSuccessorList(GeneralRcOwnedSlot owned)
        => Environment.GetEnvironmentVariable("GRC_NO_PARKEDSUCCESSORLISTHANDED") is null
            && _parkedSuccessorLists.Contains((_inst, owned.Slot));

    // Parks the call results among a self call's successors; true for each one parked.
    private bool[] ParkFreshCallResultSuccessors(TcoContext tco, int[] successorTemps, TypeRef[] types)
    {
        bool[] parked = new bool[successorTemps.Length];
        if (!GeneralRcEnabled || Environment.GetEnvironmentVariable("GRC_NO_FRESHCALLRESULTFORARENAPARAMETER") is not null)
        {
            return parked;
        }

        for (int i = 0; i < successorTemps.Length && i < types.Length && i < tco.ParamSlots.Count; i++)
        {
            TypeRef type = Prune(types[i]);
            if (!(IsFreshCallResultOfIteration(successorTemps[i])
                    || IsCountedConstructorCellOfIteration(successorTemps[i])
                    || IsOwnedJoinOfIteration(successorTemps[i])
                    || IsOwnedCopyOfCallResult(successorTemps[i])
                    || IsRetainedOwnerWithoutBoundedCopy(successorTemps[i], type))
                || tco.ParamPlacements[tco.ParamSlots[i]].Current?.Representation == TcoPlacementRepresentation.RuntimeRc
                || CanArenaReset(type)
                || type is TypeRef.TFun
                || ContainsUnresolvedLayoutType(type, [])
                || !IsGeneralRcAdmissible(type))
            {
                continue;
            }

            string doneLabel = NewLabel("fresh_call_result_not_counted");
            EmitSkipUnlessReferenceCounted(successorTemps[i], doneLabel);
            Emit(new IrInst.RcDup(NewTemp(), successorTemps[i], RuntimeManaged: true));
            KeepOwnerBehindArenaValue(successorTemps[i], type, successorTemps[i]);
            _ = _parkedSuccessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
            Emit(new IrInst.Label(doneLabel));
            parked[i] = true;
        }

        return parked;
    }

    // The round's own reference to a parked call result, released on a back edge whose parameter
    // stayed in the arena. A parameter that turned out reference counted releases it as its own.
    private void ReleaseParkedFreshCallResults(PendingTcoReset info)
    {
        for (int i = 0; i < info.FreshCallResultArgs.Length && i < info.ParamSlots.Length && i < info.ArgTypes.Length; i++)
        {
            if (!info.FreshCallResultArgs[i]
                || info.ParamPlacements[i]?.Representation == TcoPlacementRepresentation.RuntimeRc)
            {
                continue;
            }

            int successorTemp = NewTemp();
            Emit(new IrInst.LoadLocal(successorTemp, info.ParamSlots[i]));
            string doneLabel = NewLabel("fresh_call_result_released");
            EmitSkipUnlessReferenceCounted(successorTemp, doneLabel);
            EmitRuntimeManagedChildDrop(successorTemp, Prune(info.ArgTypes[i]));
            Emit(new IrInst.Label(doneLabel));
        }
    }

    private static bool ParkedCallResultReleasedBeforeCopyingReset
        => Environment.GetEnvironmentVariable("GRC_NO_PARKEDCALLRESULTBEFORECOPYINGRESET") is null;

    // A back edge that copies its successors over an amortized reset (`if c then loop(i + 1)(let x
    // = mk(i) in part(x)) else loop(i + 1)(st)`: the let's scope makes the successor a value the
    // reset copies) had no release for the round's reference at all: a round that resets hands
    // the parameter the arena copy, a round that skips the reset leaves it the counted value, and
    // either way the value the call returned stayed live, one for each such round. The parked
    // reference keeps the value until the loop returns, whichever the parameter reads, so the
    // round's own is released before the reset is decided
    // (GRC_NO_PARKEDCALLRESULTBEFORECOPYINGRESET).
    private void ReleaseParkedFreshCallResultsBeforeCopyingReset(PendingTcoReset info)
    {
        if (ParkedCallResultReleasedBeforeCopyingReset)
        {
            ReleaseParkedFreshCallResults(info);
        }
    }

    [System.Diagnostics.Conditional("DEBUG")]
    private static void AssertNoParkedFreshCallResultAtCopyingReset(PendingTcoReset info)
    {
        if (!ParkedCallResultReleasedBeforeCopyingReset)
        {
            AssertNoParkedFreshCallResultAtReset(info);
        }
    }

    // The round's reference is released on the back edges that keep the arena only. A parameter
    // that is not reference counted and has no inline value keeps every back edge of its loop from
    // resetting, so a back edge that resets has parked nothing for such a parameter.
    [System.Diagnostics.Conditional("DEBUG")]
    private static void AssertNoParkedFreshCallResultAtReset(PendingTcoReset info)
    {
        for (int i = 0; i < info.FreshCallResultArgs.Length && i < info.ParamPlacements.Length; i++)
        {
            System.Diagnostics.Debug.Assert(
                !info.FreshCallResultArgs[i] || info.ParamPlacements[i]?.Representation == TcoPlacementRepresentation.RuntimeRc,
                "a back edge that resets the arena holds a parked call result it never releases");
        }
    }

    // A reference-counted value a call of this iteration returned, which no owned slot holds: the
    // call's own result, or the slot a call's result was settled into (owned as it came, or copied
    // out of the callee's arena).
    private bool IsFreshCallResultOfIteration(int temp)
        => IsNewlyProducedRcTemp(temp)
            && !StoredIntoOwnedSlot(temp)
            && (DefinitionOf(temp) is IrInst.CallKnown or IrInst.CallClosure || IsSettledCallResult(temp));

    // A constructor cell the self call's argument builds on the counted heap while the parameter's
    // placement is open (`let w = ls(i) in loop(i + 1)(n)(Jobs(w))((r, given (j) -> show(st)))`). A
    // parameter a declined closure captures stays in the arena, and the cell, which only the
    // parameter reads, had no owner with everything in it (GRC_NO_COUNTEDCELLFORARENAPARAMETER).
    private bool IsCountedConstructorCellOfIteration(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDCELLFORARENAPARAMETER") is null
            && IsNewlyProducedRcTemp(temp)
            && !StoredIntoOwnedSlot(temp)
            && DefinitionOf(temp) is IrInst.AllocAdt { RuntimeManaged: true };

    // A successor that took a reference of its own out of an owner the iteration releases (a `let`
    // naming the value: `let more = grow(prev)(i) in loop(..)(more)(Cell(prev))`). A bounded value is
    // copied into the arena at the back edge and released there; a list or a recursive value has no
    // such copy, so its reference is parked like a call's own result
    // (GRC_NO_RETAINEDOWNERFORARENAPARAMETER).
    private bool IsRetainedOwnerWithoutBoundedCopy(int temp, TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDOWNERFORARENAPARAMETER") is null
            && IsTransferRetainedSuccessor(temp)
            && !HasBoundedCopy(type, []);

    // A successor joined from arms that each hand over a reference of their own (`loop(i + 1)(match x
    // with | _ :: t -> t | [] -> [])` retains the tail `t` of a value the round matched): nothing but
    // the parameter holds that reference, as with a call's result (GRC_NO_OWNEDJOINFORARENAPARAMETER).
    // A let around the join (`let x = mk(i) in match x with ..`) settles it into a slot of its own.
    private bool IsOwnedJoinOfIteration(int temp, int depth = 0)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEDJOINFORARENAPARAMETER") is not null || StoredIntoOwnedSlot(temp))
        {
            return false;
        }

        if (_tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
            && fact is { Representation: LoweredTempRepresentation.RuntimeRc, Producer: LoweredTempProducerKind.ControlFlowJoin }
            && (fact.Ownership == LoweredTempOwnershipKind.NewlyProduced || IsOwnedScopeJoinTemp(temp)))
        {
            return true;
        }

        return depth < 4
            && DefinitionOf(temp) is IrInst.LoadLocal load
            && IsReadOnce(load.Slot)
            && !_generalRcOwnedSlots.Any(owned => owned.Slot == load.Slot)
            && _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList() is [var settled]
            && IsOwnedJoinOfIteration(settled.Source, depth + 1);
    }

    private bool IsSettledCallResult(int temp, int depth = 0)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SETTLEDCALLRESULTFORARENAPARAMETER") is not null
            || DefinitionOf(temp) is not IrInst.LoadLocal load
            || _generalRcOwnedSlots.Any(owned => owned.Slot == load.Slot))
        {
            return false;
        }

        bool any = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.StoreLocal store || store.Slot != load.Slot)
            {
                continue;
            }

            IrInst? source = DefinitionOf(store.Source);
            bool copyOfCall = source is IrInst.CopyOutList { SrcTemp: var copied } && DefinitionOf(copied) is IrInst.CallKnown or IrInst.CallClosure;
            if (source is not (IrInst.CallKnown or IrInst.CallClosure) && !copyOfCall && !IsSettledThroughLetSlot(store.Source, depth))
            {
                return false;
            }

            any = true;
        }

        return any;
    }

    // A let around the call in the successor (`loop(i + 1)(let x = mk(i) in part(x))`) settles the
    // result into the call's slot and then into the let body's: the value read for the successor
    // is the call's result two slots on, and it was taken for no call result at all, so nothing
    // parked it and nobody released it (GRC_NO_CALLRESULTSETTLEDTHROUGHLETSLOT).
    private bool IsSettledThroughLetSlot(int temp, int depth)
        => depth < 4
            && Environment.GetEnvironmentVariable("GRC_NO_CALLRESULTSETTLEDTHROUGHLETSLOT") is null
            && DefinitionOf(temp) is IrInst.LoadLocal
            && IsSettledCallResult(temp, depth + 1);
}
