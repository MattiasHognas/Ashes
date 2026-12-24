namespace Ashes.Semantics;

// A function returning the closure an unknown callee answered (`let applied f i = f(i)(3)`, called
// with `given (i) -> given (u) -> g`): the call asked for the closure, and the callee, which returns
// a closure it captured, neither said it handed it over nor claims in its header to own its results.
// The closure is the captured one, still held by whoever made `g`. Being counted it was returned as
// it was, and the caller, taking the function's result for its own, released a reference nobody had
// given it. Such a result is retained at the return, and a caller that asks is told it is its own
// (GRC_NO_UNANSWEREDCLOSURERESULT). The header is read before the call, while the closure is certain
// to be there. Not in a loop, where an earlier round's record would be read.
public sealed partial class Lowering
{
    private static bool UnansweredClosureResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNANSWEREDCLOSURERESULT") is null;

    private void RetainUnansweredClosureResult(int resultTemp, bool answersCaller, string doneLabel)
    {
        if (!UnansweredClosureResultEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || (_tcoCtx ?? _generalRcBackEdgeLoop ?? _borrowedResultLoop) is not null)
        {
            return;
        }

        HashSet<int> calls = [];
        CollectAskedClosureCalls(resultTemp, calls, 0);
        foreach (int callTemp in calls)
        {
            (int answerSlot, int ownedByHeaderSlot) = RecordClosureAnswer(callTemp);
            string otherLabel = NewLabel("result_other_than_unanswered_closure");
            int answerTemp = NewTemp();
            Emit(new IrInst.LoadLocal(answerTemp, answerSlot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, answerTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
            foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots.Where(owned => Prune(owned.Type) is TypeRef.TFun))
            {
                int heldTemp = NewTemp();
                Emit(new IrInst.LoadLocal(heldTemp, owned.Slot));
                int differsTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(differsTemp, heldTemp, resultTemp));
                Emit(new IrInst.JumpIfFalse(differsTemp, otherLabel));
            }

            int ownedByHeaderTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownedByHeaderTemp, ownedByHeaderSlot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int borrowedTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(borrowedTemp, ownedByHeaderTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(borrowedTemp, otherLabel));
            Emit(new IrInst.RcDup(NewTemp(), resultTemp, RuntimeManaged: true));
            if (answersCaller)
            {
                AnswerCallerWithClosureCopy();
            }

            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(otherLabel));
        }
    }

    // Beside the call: what the closure's header says of its results, and the closure it answered.
    private (int AnswerSlot, int OwnedByHeaderSlot) RecordClosureAnswer(int callTemp)
    {
        int answerSlot = NewLocal();
        int ownedByHeaderSlot = NewLocal();
        int index = _inst.FindLastIndex(instruction => instruction is IrInst.CallClosure made && made.Target == callTemp);
        IrInst.CallClosure call = (IrInst.CallClosure)_inst[index];
        int headerTemp = NewTemp();
        int bitTemp = NewTemp();
        int ownedTemp = NewTemp();
        _inst.Insert(index + 1, new IrInst.StoreLocal(answerSlot, callTemp) { Location = call.Location });
        _inst.InsertRange(index,
        [
            new IrInst.LoadMemOffset(headerTemp, call.ClosureTemp, 16) { Location = call.Location },
            new IrInst.LoadConstInt(bitTemp, 63) { Location = call.Location },
            new IrInst.ShrInt(ownedTemp, headerTemp, bitTemp) { Location = call.Location },
            new IrInst.StoreLocal(ownedByHeaderSlot, ownedTemp) { Location = call.Location },
        ]);
        ShiftRecordedInstructionIndices(index, 5);
        return (answerSlot, ownedByHeaderSlot);
    }

    // The calls of unknown closures that asked for the closure they answer and whose answer the
    // result is, directly or through the slots of a join.
    private void CollectAskedClosureCalls(int temp, HashSet<int> calls, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        while (definition is IrInst.Borrow borrow)
        {
            definition = DefinitionOf(borrow.SourceTemp);
        }

        if (definition is IrInst.CallClosure call)
        {
            if (_handedOverClosureResultSlots.ContainsKey((_inst, call.Target)))
            {
                _ = calls.Add(call.Target);
            }

            return;
        }

        if (depth > 6 || definition is not IrInst.LoadLocal { Slot: int slot })
        {
            return;
        }

        foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList())
        {
            CollectAskedClosureCalls(store.Source, calls, depth + 1);
        }
    }
}
