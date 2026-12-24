namespace Ashes.Semantics;

/// <summary>
/// The arena form of a call's result that holds a closure, in a task body that keeps every value in
/// the arena and owns no counted one (<see cref="RequestsArenaResultInOlderRuleBody"/>). The callee
/// copies a result of any other type into the arena when it is asked to, but a closure, or a list,
/// tuple or constructor holding one, comes back counted however the call asks. Nothing in the body
/// owned it: <c>async(let q = pairs(i) in match q with | (f, _) :: _ -> f | [] -> st)</c> released
/// the list at the end of the let, under the closure the task was about to store, and a value nested
/// in an argument or stored in a literal was never released. The call makes the copy itself: every
/// counted cell is rebuilt in the arena, every counted closure is replaced by its arena copy, and the
/// reference handed over is released behind it. A value with a part no copy covers stays as it was;
/// a completed task's body then gives it back behind the copy of the body's own value
/// (<c>GRC_NO_TASKBODYCLOSURERESULTCOPY</c>).
/// </summary>
public sealed partial class Lowering
{
    // While set, a returned aggregate's copy also reads cells on the counted heap, and copies lists
    // of any length.
    private bool _copiesCountedCells;

    // Whether the call handed its result over: known from the callee's compiled body, or read from the
    // called closure's result bit ahead of the call. A function answering a value something else holds
    // (`let same x = x`) has the bit clear. -1 when the call that made the result is not found.
    private int CallResultOwnedFlag(int resultTemp, bool verifiedOwned)
    {
        int flagTemp = NewTemp();
        if (verifiedOwned)
        {
            Emit(new IrInst.LoadConstInt(flagTemp, 1));
            return flagTemp;
        }

        int index = _inst.FindLastIndex(instruction => instruction is IrInst.CallClosure call && call.Target == resultTemp);
        if (index < 0)
        {
            return -1;
        }

        List<IrInst> body = _inst;
        _inst = [];
        int readTemp = EmitClosureReturnsRuntimeManagedFlag(((IrInst.CallClosure)body[index]).ClosureTemp);
        List<IrInst> read = _inst;
        _inst = body;
        InsertBehindRecorded(index - 1, read);
        return readTemp;
    }

    // A suspending body follows the ownership contract, but the rules keeping a list, tuple or
    // constructor over a closure of a declined type as the caller's own value do not run in a task
    // body: `async(let _w = await sleep(0) in match pr(i) with | (f, s) -> f)` with `pr i = (mk(i),
    // tx(i))` got a counted pair nobody owned. The call takes the arena copy there too, unless the
    // body already owns the result. The references handed along as arguments have their owners in
    // such a body. Not in a loop, whose rounds own what they build
    // (GRC_NO_CONTRACTTASKBODYCLOSURERESULTCOPY).
    private bool IsUnownedClosureHolderInContractBody(int resultTemp, TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_CONTRACTTASKBODYCLOSURERESULTCOPY") is null
            && _tcoCtx is null
            && type is not TypeRef.TFun
            && HoldsDeclinedClosure(type)
            && !IsRuntimeManagedResultTemp(resultTemp)
            && !_generalRcOwnedSlots.Exists(owned => _inst.Exists(instruction => instruction is IrInst.StoreLocal store
                && store.Slot == owned.Slot
                && store.Source == resultTemp));

    // A closure the callee handed over sits in an owned slot of a suspending body, which cannot
    // settle it once the closure went into an aggregate the task answers (`[mk(i), st]`), through a
    // call answering its argument (`let r = same(q)`), or beside an arm answering an arena closure:
    // the slot stayed kept for a result that might read it. The arena copy is made at the call, the
    // closure released there and the slot emptied; with no copy the slot keeps it as before.
    private int CopyHandedOverClosureInContractBody(int closureTemp, TypeRef type)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CONTRACTTASKBODYCLOSURERESULTCOPY") is not null
            || !_inCoroutineBody
            || !_asyncBodyContract
            || _tcoCtx is not null
            || type is not TypeRef.TFun
            || !CanTestRepresentation
            || !ArenaClosureTwinEnabled
            || _collectInferredTraitElaboration
            || ContainsUnresolvedLayoutType(type, [])
            || HasFreeTypeVariables(type)
            || !HoldsDeclinedClosure(type)
            || !_handedOverClosureResultSlots.TryGetValue((_inst, closureTemp), out int ownedSlot)
            || !WithCountedCells(() => HasReturnedAggregateCopy(type, 0)))
        {
            return closureTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, closureTemp));
        string doneLabel = NewLabel("task_body_handed_closure_done");
        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, ownedSlot));
        EmitSkipUnlessReferenceCounted(heldTemp, doneLabel);
        int copyTemp = WithCountedCells(() => EmitReturnedAggregateCopy(heldTemp, type, 0, doneLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        EmitRuntimeManagedChildDrop(heldTemp, type);
        EmitClearSlot(ownedSlot);
        Emit(new IrInst.Label(doneLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, resultSlot));
        return storedTemp;
    }

    private (int Temp, TypeRef Type) CopyClosureResultIntoTaskBodyArena((int Temp, TypeRef Type) result, bool verifiedOwned, IReadOnlyList<ConsumedRuntimeArgument> arguments, int handedOverTemp = -1)
    {
        TypeRef type = Prune(result.Type);
        if (CopyHandedOverClosureInContractBody(result.Temp, type) is int handedTemp && handedTemp != result.Temp)
        {
            return (handedTemp, result.Type);
        }

        if (!OlderRuleBodyArenaResultEnabled
            || !AsyncCalleeContractEnabled
            || !_inCoroutineBody
            || (_asyncBodyContract && !IsUnownedClosureHolderInContractBody(result.Temp, type))
            || !CanTestRepresentation
            || !ArenaClosureTwinEnabled
            || _collectInferredTraitElaboration
            || !HoldsClosurePart(type, 0)
            || ContainsUnresolvedLayoutType(type, [])
            || HasFreeTypeVariables(type)
            || TypeHoldsResource(type, 0)
            || !WithCountedCells(() => HasReturnedAggregateCopy(type, 0))
            || Environment.GetEnvironmentVariable("GRC_NO_TASKBODYCLOSURERESULTCOPY") is not null)
        {
            return result;
        }

        int ownedFlagTemp = EitherFlag(CallResultOwnedFlag(result.Temp, verifiedOwned), handedOverTemp);
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, result.Temp));
        string doneLabel = NewLabel("task_body_closure_result_done");
        string keptLabel = NewLabel("task_body_closure_result_kept");
        EmitArenaResultCopyAheadOfArguments(result, verifiedOwned, arguments, resultSlot, doneLabel);
        EmitSkipUnlessReferenceCounted(result.Temp, doneLabel);
        int copyTemp = WithCountedCells(() => EmitReturnedAggregateCopy(result.Temp, type, 0, keptLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        if (!_asyncBodyContract)
        {
            ReleaseArgumentsBehindClosureResultCopy(type, verifiedOwned, arguments);
        }

        if (ownedFlagTemp >= 0)
        {
            Emit(new IrInst.JumpIfFalse(ownedFlagTemp, doneLabel));
            EmitRuntimeManagedChildDrop(result.Temp, type);
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keptLabel));
        if (ownedFlagTemp >= 0)
        {
            Emit(new IrInst.JumpIfFalse(ownedFlagTemp, doneLabel));
            KeepOwnerOfCompletedTask(result.Temp, type);
        }

        Emit(new IrInst.Label(doneLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, resultSlot));
        return (storedTemp, result.Type);
    }

    // Set where one of two flags is; -1 stands for a flag there is none of.
    private int EitherFlag(int leftTemp, int rightTemp)
    {
        if (leftTemp < 0 || rightTemp < 0)
        {
            return Math.Max(leftTemp, rightTemp);
        }

        int eitherTemp = NewTemp();
        Emit(new IrInst.OrInt(eitherTemp, leftTemp, rightTemp));
        return eitherTemp;
    }

    // The references the call was handed for its result to keep, where the callee did not take them
    // over: a closure result may be the argument itself, so the call left them to an owner this body
    // does not have. Behind the copy the result is read no more, whatever it was. A list or tuple known
    // to come back owned already had them released.
    private void ReleaseArgumentsBehindClosureResultCopy(TypeRef resultType, bool verifiedOwned, IReadOnlyList<ConsumedRuntimeArgument> arguments)
    {
        HashSet<int> released = [];
        foreach (ConsumedRuntimeArgument argument in arguments)
        {
            if (IsReleasedBehindClosureResultCopy(argument, resultType, verifiedOwned) && released.Add(argument.Temp))
            {
                EmitHandedOverArgumentRelease(argument.Temp, Prune(argument.Type), argument.AdoptionFlagTemp, -1);
            }
        }
    }

    private bool IsReleasedBehindClosureResultCopy(ConsumedRuntimeArgument argument, TypeRef resultType, bool verifiedOwned)
    {
        TypeRef type = Prune(argument.Type);
        return (resultType is TypeRef.TFun
                || (!verifiedOwned && CallResultMayContainArgumentType(resultType, type, new HashSet<string>(StringComparer.Ordinal))))
            && argument.AdoptionFlagTemp >= 0
            && !CanArenaReset(type)
            && !ContainsUnresolvedLayoutType(type, []);
    }

    // A callee storing its arguments as they came (`consOn(st)(xs)` with `let consOn f xs = f :: xs`)
    // answers an arena cell borrowing the references the call was handed. The body reads the
    // result's independent copy instead, which shares nothing with it, and the references are
    // released behind the copy. With no copy to make both stay as they were. Nothing is copied
    // for a call that was handed no such reference. The empty list takes this path too, so a callee
    // known to hand its list over, behind which the references are released already, declines
    // (GRC_NO_TASKBODYARENARESULTARGUMENTS).
    private void EmitArenaResultCopyAheadOfArguments((int Temp, TypeRef Type) result, bool verifiedOwned, IReadOnlyList<ConsumedRuntimeArgument> arguments, int resultSlot, string doneLabel)
    {
        TypeRef type = Prune(result.Type);
        if (Environment.GetEnvironmentVariable("GRC_NO_TASKBODYARENARESULTARGUMENTS") is not null
            || _asyncBodyContract
            || !arguments.Any(argument => IsReleasedBehindClosureResultCopy(argument, type, verifiedOwned)))
        {
            return;
        }

        string arenaLabel = NewLabel("task_body_arena_result");
        string countedLabel = NewLabel("task_body_counted_result");
        EmitSkipUnlessReferenceCounted(result.Temp, arenaLabel);
        Emit(new IrInst.Jump(countedLabel));
        Emit(new IrInst.Label(arenaLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitIndependentTaskBodyCopy(result.Temp, type, doneLabel)));
        ReleaseArgumentsBehindClosureResultCopy(type, verifiedOwned, arguments);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(countedLabel));
    }

    // A list, tuple or constructor without a closure in it, which the arena deep copy covers whole.
    private bool IsPlainPartWithArenaCopy(TypeRef type)
        => type is TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TBytes
            && !HoldsClosurePart(type, 0)
            && !ContainsUnresolvedLayoutType(type, [])
            && ArenaCopySharesNothingValue(type);

    private T WithCountedCells<T>(Func<T> lower)
    {
        bool saved = _copiesCountedCells;
        _copiesCountedCells = true;
        T lowered = lower();
        _copiesCountedCells = saved;
        return lowered;
    }

    // A list of any length, cell by cell; each copied cell is stored as its predecessor's tail.
    private int EmitCountedListArenaCopy(int listTemp, TypeRef elementType, string keptLabel)
    {
        int headSlot = NewLocal();
        int sourceSlot = NewLocal();
        int previousSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(headSlot, zeroTemp));
        Emit(new IrInst.StoreLocal(previousSlot, zeroTemp));
        Emit(new IrInst.StoreLocal(sourceSlot, listTemp));
        string loopLabel = NewLabel("counted_list_arena_copy");
        string doneLabel = NewLabel("counted_list_arena_copy_done");
        Emit(new IrInst.Label(loopLabel));
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, sourceSlot));
        int nilTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(nilTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, sourceTemp, nilTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, sourceTemp, 0));
        int copiedHeadTemp = EmitReturnedAggregateCopy(headTemp, elementType, 0, keptLabel);
        AppendListCell(copiedHeadTemp, headSlot, previousSlot, nilTemp);
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, sourceTemp, 8));
        Emit(new IrInst.StoreLocal(sourceSlot, tailTemp));
        Emit(new IrInst.Jump(loopLabel));
        Emit(new IrInst.Label(doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, headSlot));
        return copyTemp;
    }

    // A new arena cell over the head, stored as the previous cell's tail or, the first, as the list.
    private void AppendListCell(int headTemp, int headSlot, int previousSlot, int nilTemp)
    {
        string firstLabel = NewLabel("counted_list_arena_copy_first");
        string nextLabel = NewLabel("counted_list_arena_copy_next");
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, headTemp));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, nilTemp));
        int previousTemp = NewTemp();
        Emit(new IrInst.LoadLocal(previousTemp, previousSlot));
        int hasPreviousTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasPreviousTemp, previousTemp, nilTemp));
        Emit(new IrInst.JumpIfFalse(hasPreviousTemp, firstLabel));
        Emit(new IrInst.StoreMemOffset(previousTemp, 8, cellTemp));
        Emit(new IrInst.Jump(nextLabel));
        Emit(new IrInst.Label(firstLabel));
        Emit(new IrInst.StoreLocal(headSlot, cellTemp));
        Emit(new IrInst.Label(nextLabel));
        Emit(new IrInst.StoreLocal(previousSlot, cellTemp));
    }
}
