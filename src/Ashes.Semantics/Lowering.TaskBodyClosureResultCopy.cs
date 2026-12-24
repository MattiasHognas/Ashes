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

    private (int Temp, TypeRef Type) CopyClosureResultIntoTaskBodyArena((int Temp, TypeRef Type) result)
    {
        TypeRef type = Prune(result.Type);
        if (!OlderRuleBodyArenaResultEnabled
            || !AsyncCalleeContractEnabled
            || !_inCoroutineBody
            || _asyncBodyContract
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

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, result.Temp));
        string doneLabel = NewLabel("task_body_closure_result_done");
        string keptLabel = NewLabel("task_body_closure_result_kept");
        EmitSkipUnlessReferenceCounted(result.Temp, doneLabel);
        int copyTemp = WithCountedCells(() => EmitReturnedAggregateCopy(result.Temp, type, 0, keptLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        EmitRuntimeManagedChildDrop(result.Temp, type);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keptLabel));
        KeepOwnerOfCompletedTask(result.Temp, type);
        Emit(new IrInst.Label(doneLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, resultSlot));
        return (storedTemp, result.Type);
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
