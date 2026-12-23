namespace Ashes.Semantics;

/// <summary>
/// A loop whose rebuilt closure parameter stays in the arena returns an arena result
/// (ForgetCountedResultOfDeclinedSuccessorLoop): its caller releases nothing. An exit that returns
/// the closure a call made (<c>if i == 100 then mk(i) else let p = pair(f)(mk(1)) in go(i - 1)(given
/// (x) -> both(p)(x) - x)</c>) returns a counted closure the loop owns all the same, and nobody was
/// told. The reference such an exit took is noted in a slot; at the return, a result that is the
/// slot's value is handed to a caller that asks for the closure whole, as a function without a loop
/// hands over an owned slot's value (TryHandOverOwnedResultWhole). An exit beside one returning
/// another closure keeps its reference in the slot of the mixed join
/// (KeepOwnedClosureArmsOfMixedJoin), which is handed over the same way
/// (<c>GRC_NO_LOOPEXITCALLCLOSURE</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool LoopExitCallClosureEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITCALLCLOSURE") is null;

    // The slots a mixed join keeps its owned arm's closure in, by body.
    private readonly HashSet<(List<IrInst> Body, int Slot)> _mixedJoinOwnedClosureSlots = [];

    private void HandOverLoopExitCallClosure(string label, int resultTemp, TypeRef resultType, bool inLoop)
    {
        if (!LoopExitCallClosureEnabled
            || !inLoop
            || !GeneralRcEnabled
            || !WholeResultHandOverEnabled
            || !TupleResultPartsEnabled
            || _inCoroutineBody
            || Prune(resultType) is not TypeRef.TFun
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is not { } tco
            || !_declinedSuccessorLoops.Contains(tco))
        {
            return;
        }

        List<IrInst.StoreLocal> exits = [];
        CollectOwnedCallExits(resultTemp, tco, exits, 0);
        List<int> slots = [.. _mixedJoinOwnedClosureSlots.Where(kept => ReferenceEquals(kept.Body, _inst)).Select(kept => kept.Slot)];
        foreach (IrInst.StoreLocal exit in exits)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, exit));
            int exitSlot = NewLocal();
            _inst.Insert(index + 1, new IrInst.StoreLocal(exitSlot, exit.Source));
            ShiftRecordedInstructionIndices(index, 1);
            slots.Add(exitSlot);
        }

        if (slots.Count == 0)
        {
            return;
        }

        string doneLabel = NewLabel("loop_exit_closure_not_handed_over");
        EmitJumpUnlessTuplePartsRequested(doneLabel);
        EmitSkipUnlessReferenceCounted(resultTemp, doneLabel);
        foreach (int slot in slots)
        {
            string nextLabel = NewLabel("loop_exit_closure_other_value");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
            EmitClearSlot(slot);
            EmitResultHandOverMask(WholeResultHandedOverBit);
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Label(doneLabel));
        _wholeResultHandOverLabels.Add(label);
        _tupleResultPartLabels.TryAdd(label, []);
    }

    // The stores of a call's owned closure into the result's join, through joins of joins. A named
    // slot is a let or a binder, which owns what it holds, and a value read anywhere else may have
    // another owner: neither is followed. A let whose one read is the result (`let g = mk(i) in g`)
    // gave its closure up to it and releases nothing: it is followed (GRC_NO_LOOPEXITLETCLOSURE).
    private void CollectOwnedCallExits(int temp, TcoContext tco, List<IrInst.StoreLocal> exits, int depth)
    {
        if (depth >= 8
            || DefinitionOf(temp) is not IrInst.LoadLocal load
            || tco.ParamSlots.Contains(load.Slot)
            || (_localNames.ContainsKey(load.Slot) && !IsLetMovedIntoResult(load.Slot))
            || _generalRcOwnedSlots.Exists(owned => owned.Slot == load.Slot))
        {
            return;
        }

        foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList())
        {
            if (DefinitionOf(store.Source) is IrInst.CallClosure)
            {
                if (IsRuntimeManagedResultTemp(store.Source) && UseCountOfTemp(store.Source) == 1)
                {
                    exits.Add(store);
                }
            }
            else if (UseCountOfTemp(store.Source) == 1)
            {
                CollectOwnedCallExits(store.Source, tco, exits, depth + 1);
            }
        }
    }

    // A named slot stored once and read once, by the result.
    private bool IsLetMovedIntoResult(int slot)
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITLETCLOSURE") is null
            && _inst.Count(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot) == 1
            && _inst.Count(instruction => instruction is IrInst.LoadLocal read && read.Slot == slot) == 1;
}
