using Ashes.Frontend;

namespace Ashes.Semantics;

// The owners a function hands over with an arena result, in a task body. `async(match bx(i) with
// | Box(x, s) -> [] | Hollow -> st)` with `bx i = Box(mk(i), tx(i))`: the box is an arena cell and
// the text in it a counted value of the function, which offers it to a caller that asks
// (Lowering.KeptOwnerHandOver.cs). A task body never asked, since it has no return to release such
// an owner at, and the body may answer any part of the box, so the text was left to nobody, once
// per task. The body asks, and where an owner comes with the result it takes a copy of the result
// that shares nothing with it, at the call, before anything reads the result: every cell rebuilt,
// every string copied, every closure, counted or not, replaced by its independent copy. The owners
// are released right behind that copy. One holding a part no copy covers is left as it was and its
// owners with it (GRC_NO_TASKBODYKEPTOWNERS).
//
// A function offers its owners while its result is in the arena, and may rebuild the result on the
// counted heap behind that (`| _ -> Plain(tx(i))` beside an arm with a closure). A counted cell holds
// references of its own to every part, so the owners are released there too, behind whatever the
// body makes of the result, and the result is the body's to release where the callee noted that it
// handed it over (GRC_NO_TASKBODYCOUNTEDRESULTOWNERS).
public sealed partial class Lowering
{
    // The local holding what the callee of the call being finished handed over, and its type.
    private (List<IrInst> Body, int Slot, TypeRef Type, int WholeResultTemp)? _taskBodyKeptOwners;

    // Asked at the last application, for a result the body can copy: by the contract of the named
    // function, or of a function the call cannot name with a request naming no one.
    private KeptOwnerContract? TaskBodyKeptOwnerContract(Expr rootExpr, int argumentCount, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_TASKBODYKEPTOWNERS") is not null
            || !_inCoroutineBody
            || !KeptOwnerHandOverEnabled
            || Prune(resultType) is TypeRef.TFun
            || !TakesClosureHolderCopyInTaskBody(resultType))
        {
            return null;
        }

        return ErasedKeptOwnerEnabled && !TryResolveKnownFunctionLabel(rootExpr, out _)
            ? ErasedKeptOwnerContract
            : KeptOwnerContractOfNamedFunction(rootExpr, argumentCount);
    }

    // A result holding a closure, of a type every part of which has an arena copy. A body without an
    // await is lowered with the ownership contract off; it is noted only where the function
    // creating the task follows the contract.
    private bool TakesClosureHolderCopyInTaskBody(TypeRef resultType)
    {
        TypeRef type = Prune(resultType);
        return OlderRuleBodyArenaResultEnabled
            && AsyncCalleeContractEnabled
            && (GeneralRcEnabled || (_completedTaskOwners is { } completed && ReferenceEquals(completed.Body, _inst)))
            && CanTestRepresentation
            && ArenaClosureTwinEnabled
            && !_collectInferredTraitElaboration
            && HoldsClosurePart(type, 0)
            && !ContainsUnresolvedLayoutType(type, [])
            && !HasFreeTypeVariables(type)
            && !TypeHoldsResource(type, 0)
            && WithCountedCells(() => HasReturnedAggregateCopy(type, 0));
    }

    // Reads the callee's answer out of the request cell into a local of the body, empty when the
    // callee handed nothing over.
    private void ReceiveTaskBodyKeptOwners(KeptOwnerRequest request)
    {
        int ownersSlot = NewLocal();
        EmitClearSlot(ownersSlot);
        string doneLabel = NewLabel("task_body_kept_owners_none");
        int ownersTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(ownersTemp, request.CellTemp, 8));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, request.Contract.Identity));
        int answeredTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(answeredTemp, ownersTemp, identityTemp));
        Emit(new IrInst.JumpIfFalse(answeredTemp, doneLabel));
        Emit(new IrInst.StoreLocal(ownersSlot, ownersTemp));
        Emit(new IrInst.Label(doneLabel));
        _taskBodyKeptOwners = (_inst, ownersSlot, request.Contract.BagType, WholeResultHandedToTaskBody(request.CellTemp));
    }

    // One where the callee handed its counted result over, which it notes in the same cell: neither
    // its compiled body nor its closure's bit says so, as it answers an arena result to others. -1 with
    // the rule off.
    private int WholeResultHandedToTaskBody(int maskCellTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_TASKBODYCOUNTEDRESULTOWNERS") is not null)
        {
            return -1;
        }

        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int markTemp = NewTemp();
        Emit(new IrInst.AndInt(markTemp, EmitHandOverMaskLoad(maskCellTemp), bitTemp));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(handedTemp, markTemp, bitTemp));
        return handedTemp;
    }

    // The call's result as the body reads it: its independent copy where owners came with it, their
    // release behind the copy, and what a task body makes of any other call's result where none did
    // or no copy was made.
    private (int Temp, TypeRef Type) CopyResultAheadOfTaskBodyKeptOwners((int Temp, TypeRef Type) result, bool verifiedOwned, IReadOnlyList<ConsumedRuntimeArgument> arguments)
    {
        (List<IrInst> Body, int Slot, TypeRef Type, int WholeResultTemp)? received = _taskBodyKeptOwners;
        _taskBodyKeptOwners = null;
        if (received is not { } owners || !ReferenceEquals(owners.Body, _inst))
        {
            return CopyClosureResultIntoTaskBodyArena(result, verifiedOwned, arguments);
        }

        TypeRef type = Prune(result.Type);
        int resultSlot = NewLocal();
        string otherwiseLabel = NewLabel("task_body_kept_owners_stay");
        string doneLabel = NewLabel("task_body_kept_owners_done");
        int countedOwnersSlot = Environment.GetEnvironmentVariable("GRC_NO_TASKBODYCOUNTEDRESULTOWNERS") is null ? NewLocal() : -1;
        if (countedOwnersSlot >= 0)
        {
            EmitClearSlot(countedOwnersSlot);
        }

        int ownersTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownersTemp, owners.Slot));
        EmitSkipUnlessReferenceCounted(ownersTemp, otherwiseLabel);
        string arenaLabel = NewLabel("task_body_result_in_arena");
        EmitSkipUnlessReferenceCounted(result.Temp, arenaLabel);
        if (countedOwnersSlot >= 0)
        {
            Emit(new IrInst.StoreLocal(countedOwnersSlot, ownersTemp));
        }

        Emit(new IrInst.Jump(otherwiseLabel));
        Emit(new IrInst.Label(arenaLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitIndependentTaskBodyCopy(result.Temp, type, otherwiseLabel)));
        EmitRuntimeManagedChildDrop(ownersTemp, owners.Type);
        if (!_asyncBodyContract && Environment.GetEnvironmentVariable("GRC_NO_TASKBODYARENARESULTARGUMENTS") is null)
        {
            ReleaseArgumentsBehindClosureResultCopy(type, verifiedOwned, arguments);
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(otherwiseLabel));
        (int otherTemp, _) = CopyClosureResultIntoTaskBodyArena(result, verifiedOwned, arguments, owners.WholeResultTemp);
        Emit(new IrInst.StoreLocal(resultSlot, otherTemp));
        if (countedOwnersSlot >= 0)
        {
            int countedOwnersTemp = NewTemp();
            Emit(new IrInst.LoadLocal(countedOwnersTemp, countedOwnersSlot));
            EmitSkipUnlessReferenceCounted(countedOwnersTemp, doneLabel);
            EmitRuntimeManagedChildDrop(countedOwnersTemp, owners.Type);
        }

        Emit(new IrInst.Label(doneLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, resultSlot));
        return (storedTemp, result.Type);
    }

    // Jumps to the label, with nothing released, where a part has no copy.
    private int EmitIndependentTaskBodyCopy(int valueTemp, TypeRef type, string noCopyLabel)
    {
        bool saved = _independentReturnedCopy;
        _independentReturnedCopy = true;
        int copyTemp = WithCountedCells(() => EmitReturnedAggregateCopy(valueTemp, type, 0, noCopyLabel));
        _independentReturnedCopy = saved;
        return copyTemp;
    }
}
