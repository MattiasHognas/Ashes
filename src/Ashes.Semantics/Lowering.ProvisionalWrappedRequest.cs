namespace Ashes.Semantics;

/// <summary>
/// The wrapped own-field request of a call whose result type is still a variable where the call is
/// lowered (<c>GRC_NO_PROVISIONALWRAPPEDREQUEST</c>): an unknown callee, a parameter say, applied
/// before the match that pins its result to <c>Result(Str, List(Job))</c>. The call passes the
/// request with its constant cleared, and the caller's keep of a handed-over cell is emitted
/// beside it, unregistered. Once the function's body is lowered and the type is known, a request
/// the caller can take is switched on (its constant set) and its slot registered, released at the
/// function's exit like any kept cell; any other stays cleared, so the callee hands nothing over and
/// the slot stays zero.
/// </summary>
public sealed partial class Lowering
{
    private static bool ProvisionalWrappedRequestEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_PROVISIONALWRAPPEDREQUEST") is null;

#pragma warning disable MA0005, CA1825 // A distinct instance: the provisional request is recognised by this array.
    private static readonly int[] ProvisionalWrappedOwnFieldParts = new int[0];
#pragma warning restore MA0005, CA1825

    private sealed record ProvisionalWrappedKeep(int Slot, int ResultTemp, TypeRef ResultType, TupleResultPartsRequest Request, int BitTemp, int WholeTemp);

    private readonly Dictionary<List<IrInst>, List<ProvisionalWrappedKeep>> _provisionalWrappedKeeps = new(ReferenceEqualityComparer.Instance);

    // Outside any loop only: a loop's back edges are settled from the slots registered while its
    // body is lowered, which a slot registered at the return would miss.
    private bool IsProvisionalWrappedResultType(TypeRef resultType)
        => ProvisionalWrappedRequestEnabled
            && WrappedOwnFieldHandOverEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && !_inCoroutineBody
            && (_tcoCtx ?? _generalRcBackEdgeLoop) is null
            && Prune(resultType) is TypeRef.TVar;

    private int[]? ProvisionalWrappedOwnFieldRequest(TypeRef resultType)
        => TupleResultPartsSignalEnabled && IsProvisionalWrappedResultType(resultType) ? ProvisionalWrappedOwnFieldParts : null;

    private static long TupleResultPartsRequestConstant(int[] parts)
        => ReferenceEquals(parts, ProvisionalWrappedOwnFieldParts) ? 0 : TupleResultPartsRequestBit;

    // The provisional request of the call producing the result, taken off the pending requests;
    // null for any other request, which stays where it is.
    private TupleResultPartsRequest? TakeProvisionalWrappedRequest(int resultTemp, TypeRef resultType)
    {
        if (!IsProvisionalWrappedResultType(resultType))
        {
            return null;
        }

        for (int i = _inst.Count - 1; i >= 0 && i >= _inst.Count - 64; i--)
        {
            if (_inst[i] is IrInst.CallClosure call && call.Target == resultTemp)
            {
                return _tupleResultPartsRequests.TryGetValue(call, out TupleResultPartsRequest? request)
                    && ReferenceEquals(request.Parts, ProvisionalWrappedOwnFieldParts)
                    && _tupleResultPartsRequests.Remove(call)
                    ? request
                    : null;
            }
        }

        return null;
    }

    // The keep of KeepHandedOverClosureResult without its registration: the slot holds the cell
    // only when the callee says it handed it over, which it cannot until the request is switched on.
    private int KeepProvisionalWrappedResult(int resultTemp, TypeRef resultType, TupleResultPartsRequest request)
    {
        int maskTemp = EmitHandOverMaskLoad(request.MaskCellTemp);
        int ownedSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        string keptLabel = NewLabel("provisional_result_not_handed_over");
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.AndInt(wholeTemp, maskTemp, bitTemp));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, wholeTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, keptLabel));
        Emit(new IrInst.StoreLocal(ownedSlot, resultTemp));
        Emit(new IrInst.Label(keptLabel));
        if (!_provisionalWrappedKeeps.TryGetValue(_inst, out List<ProvisionalWrappedKeep>? keeps))
        {
            keeps = [];
            _provisionalWrappedKeeps[_inst] = keeps;
        }

        keeps.Add(new ProvisionalWrappedKeep(ownedSlot, resultTemp, resultType, request, bitTemp, wholeTemp));
        return resultTemp;
    }

    private static bool RetiredKeepStoreRemovalEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RETIREDKEEPSTOREREMOVAL") is null;

    // A retired keep's store of the call result into its slot, never reached once the mask reads
    // zero, taken out: left in, it was a second reader of the result, so a function returning that
    // result through a join (`if flag then f(x) else x`) no longer saw the call as its result and
    // left it asking for an arena result of its own, a copy in the region its caller reclaims.
    private void RemoveRetiredKeepStore(ProvisionalWrappedKeep keep)
    {
        if (!RetiredKeepStoreRemovalEnabled)
        {
            return;
        }

        int index = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == keep.Slot && store.Source == keep.ResultTemp);
        if (index >= 0)
        {
            _inst[index] = new IrInst.LoadConstInt(NewTemp(), 0) { Location = _inst[index].Location };
        }
    }

    // At the function's return, before its owned slots are settled: a keep whose call's type is now
    // one the caller takes whole (no constructor filter needed) is switched on and its slot
    // registered as a wrapped own-field keep: the return withdraws it again, as it does any such
    // request, when the function's result may reach the cell. Answers the function's result type.
    private TypeRef ActivateProvisionalWrappedRequests(TypeRef functionResultType)
    {
        if (!_provisionalWrappedKeeps.Remove(_inst, out List<ProvisionalWrappedKeep>? keeps))
        {
            return functionResultType;
        }

        foreach (ProvisionalWrappedKeep keep in keeps)
        {
            TypeRef resultType = Prune(keep.ResultType);
            if (ContainsUnresolvedLayoutType(resultType, [])
                || ContainsUnresolvedLayoutType(Prune(functionResultType), [])
                || !((TakesWrappedOwnFieldResult(resultType) && IsWrappedOwnFieldType(resultType)) || TakesClosureListOfOpenCall(resultType) || TakesClosureTupleOfOpenCall(resultType)))
            {
                bool kept = KeepsCountedResultOfOpenCall(keep, resultType, functionResultType);
                RetireProvisionalRequest(keep.Request.MaskCellTemp);
                if (!kept)
                {
                    _ = _unownedOpenCallResults.Add((_inst, keep.ResultTemp));
                    RemoveRetiredKeepStore(keep);
                }

                continue;
            }

            int index = _inst.FindIndex(instruction => instruction is IrInst.LoadConstInt constant && constant.Target == keep.Request.ConstantTemp);
            if (index < 0)
            {
                continue;
            }

            _inst[index] = ((IrInst.LoadConstInt)_inst[index]) with { Value = TupleResultPartsRequestBit };
            HandedOverClosureResults().Temps.Add(keep.ResultTemp);
            NoteWrappedOwnFieldSlotRequest(RegisterGeneralRcOwnedSlot(keep.Slot, resultType), keep.ResultTemp, keep.Request with { Parts = WrappedOwnFieldOnlyParts });
            KeepPartsOfOpenCallTuple(keep, resultType);
        }

        return functionResultType;
    }

    private static bool CountedResultOfOpenCallEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_COUNTEDRESULTOFOPENCALL") is null;

    // A list of closures is asked for as a call that knows its type asks for it
    // (UnknownCalleeClosureListRequest): only a list the callee says it handed over is kept.
    private bool TakesClosureListOfOpenCall(TypeRef resultType)
        => CountedResultOfOpenCallEnabled && UnknownCalleeClosureListRequest(resultType) is not null;

    // A tuple with a closure in it is asked for whole, as UnknownCalleeWholeTupleRequest asks for a
    // known one (`match run(4)((made(2), "")) with | (f, _) -> f`, `run` a parameter making the pair for
    // the call): the callee's answer says whether the tuple is the caller's. Left out, the tuple was
    // nobody's, and the closure matched out of it and retained for the result leaked beside it
    // (GRC_NO_TUPLEOFOPENCALL).
    private bool TakesClosureTupleOfOpenCall(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLEOFOPENCALL") is null && TakesFreshClosureTuple(resultType);

    // The callee may be unable to build the tuple counted (`threefold n i st = (i, made(n), text(n + 1))`,
    // `i` of a type it does not know): asked for the whole, it answers with an arena tuple and the bits
    // of the parts it gave a reference each. Such a part is this function's as the whole tuple would
    // be, and waits in a slot of its own beside the tuple's. The request is the tuple's: where the
    // function's result may reach the call's, the return withdraws it, no bit is set and the slots stay
    // empty (GRC_NO_TUPLEPARTSOFOPENCALL).
    private void KeepPartsOfOpenCallTuple(ProvisionalWrappedKeep keep, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_TUPLEPARTSOFOPENCALL") is not null
            || resultType is not TypeRef.TTuple tuple
            || !TakesClosureTupleOfOpenCall(resultType)
            || DefinitionOf(keep.WholeTemp) is not IrInst.AndInt { Left: int maskTemp })
        {
            return;
        }

        int store = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal kept && kept.Slot == keep.Slot && kept.Source == keep.ResultTemp);
        if (store < 0 || store + 1 >= _inst.Count || _inst[store + 1] is not IrInst.Label)
        {
            return;
        }

        List<(int Slot, TypeRef Type)> parts = [];
        List<IrInst> function = _inst;
        List<IrInst> buffer = [];
        _inst = buffer;
        try
        {
            for (int index = 0; index < tuple.Elements.Count; index++)
            {
                TypeRef part = Prune(tuple.Elements[index]);
                if (CanArenaReset(part))
                {
                    continue;
                }

                int slot = NewLocal();
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                Emit(new IrInst.StoreLocal(slot, zeroTemp));
                string absentLabel = NewLabel("open_call_tuple_part_not_handed_over");
                EmitJumpUnlessMaskBit(maskTemp, 1L << index, absentLabel);
                int partTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(partTemp, keep.ResultTemp, index * 8));
                EmitSkipUnlessReferenceCounted(partTemp, absentLabel);
                Emit(new IrInst.StoreLocal(slot, partTemp));
                Emit(new IrInst.Label(absentLabel));
                parts.Add((slot, part));
            }
        }
        finally
        {
            _inst = function;
        }

        _inst.InsertRange(store + 2, buffer);
        ShiftRecordedInstructionIndices(store + 1, buffer.Count);
        foreach ((int slot, TypeRef type) in parts)
        {
            RegisterGeneralRcOwnedSlot(slot, type);
        }
    }

    // Any other type a call takes over as it is asks for nothing: a call that knows it reads from
    // the closure whether its body answers a counted value, which is the caller's then
    // (UnknownCalleeDeepCopiedAdtResultOwnedAtRunTime). A call lowered while its result was still a
    // variable (`let row run = let a = run(0)(3)(Hollow) in show(a)`) read nothing, and the counted
    // value was left to nobody. Its keep now goes by the closure's word instead of the mask, read in
    // place of a store into the retired mask cell: ahead of the call, while the closure is certain to
    // be there (GRC_NO_COUNTEDRESULTOFOPENCALL). Only for the types that call reads the word for:
    // one of the contract's is handed over by another bit, and the rest are kept by the mask.
    //
    // The call made with an open type asked for an arena result beside its caller's list of owners,
    // and a function with no arena copy to answer with pushes its counted value onto that list
    // (Lowering.OwnedResultToUnknownCaller.cs): kept here as well, the value was released twice. The
    // request is cleared, as the call that knows the type makes none, and nothing is pushed.
    private bool KeepsCountedResultOfOpenCall(ProvisionalWrappedKeep keep, TypeRef resultType, TypeRef functionResultType)
    {
        if (!CountedResultOfOpenCallEnabled
            || resultType is not TypeRef.TNamedType
            || ContainsUnresolvedLayoutType(resultType, [])
            || ContainsUnresolvedLayoutType(Prune(functionResultType), [])
            || !IsDeepCopiedOnlyCallResultAdt(resultType))
        {
            return false;
        }

        int store = _inst.FindIndex(instruction => instruction is IrInst.StoreMemOffset cell && cell.BasePtr == keep.Request.MaskCellTemp);
        int call = _inst.FindIndex(Math.Max(store, 0), instruction => instruction is IrInst.CallClosure made && made.Target == keep.ResultTemp);
        if (store < 0 || call < 0)
        {
            return false;
        }

        int bit = _inst.FindIndex(call, instruction => instruction is IrInst.LoadConstInt constant && constant.Target == keep.BitTemp);
        int test = _inst.FindIndex(call, instruction => instruction is IrInst.AndInt and && and.Target == keep.WholeTemp);
        int closureTemp = ((IrInst.CallClosure)_inst[call]).ClosureTemp;
        if (bit < 0
            || test < 0
            || _inst.FindIndex(0, store, instruction => DefinesTemp(instruction, closureTemp)) < 0
            || !CancelArenaResultRequestOfCall(call, keep.ResultTemp))
        {
            return false;
        }

        int closureWordTemp = NewTemp();
        _inst[store] = new IrInst.LoadMemOffset(closureWordTemp, closureTemp, 16) { Location = _inst[store].Location };
        _inst[bit] = new IrInst.LoadConstInt(keep.BitTemp, 63) { Location = _inst[bit].Location };
        _inst[test] = new IrInst.ShrInt(keep.WholeTemp, closureWordTemp, keep.BitTemp) { Location = _inst[test].Location };
        RegisterGeneralRcOwnedSlot(keep.Slot, resultType);
        return true;
    }

    // A request left off costs nothing at run time: its mask cell is never allocated, written or
    // read (the callee reads none without the request bit), so a generic function applying a
    // parameter (`resolve(Unit)` in a body whose error type stays a variable) allocates nothing
    // per call. A call that hands its caller's request for owners on carries the caller's own cell
    // then: with no cell the callee pushed them through a null address.
    private void RetireProvisionalRequest(int maskCellTemp)
    {
        int allocation = _ownersHandedOnCells.RemoveAll(handed => ReferenceEquals(handed.Body, _inst) && handed.Cell == maskCellTemp) > 0
            ? _inst.FindIndex(instruction => instruction is IrInst.Alloc alloc && alloc.Target == maskCellTemp
                || instruction is IrInst.AllocStack frameCell && frameCell.Target == maskCellTemp)
            : -1;
        if (allocation >= 0)
        {
            int wordTemp = NewTemp();
            int addressBitsTemp = NewTemp();
            _inst[allocation] = new IrInst.LoadArgumentOwnership(wordTemp) { Location = _inst[allocation].Location };
            _inst.InsertRange(allocation + 1, [new IrInst.LoadConstInt(addressBitsTemp, TupleResultPartsMaskAddressBits), new IrInst.AndInt(maskCellTemp, wordTemp, addressBitsTemp)]);
            ShiftRecordedInstructionIndices(allocation, 2);
        }

        for (int index = 0; index < _inst.Count; index++)
        {
            _inst[index] = _inst[index] switch
            {
                IrInst.Alloc alloc when alloc.Target == maskCellTemp => new IrInst.LoadConstInt(maskCellTemp, 0) { Location = alloc.Location },
                IrInst.AllocStack frameCell when frameCell.Target == maskCellTemp => new IrInst.LoadConstInt(maskCellTemp, 0) { Location = frameCell.Location },
                IrInst.StoreMemOffset store when store.BasePtr == maskCellTemp => new IrInst.LoadConstInt(NewTemp(), 0) { Location = store.Location },
                IrInst.LoadMemOffset load when load.BasePtr == maskCellTemp => new IrInst.LoadConstInt(load.Target, 0) { Location = load.Location },
                IrInst other => other,
            };
        }
    }
}
