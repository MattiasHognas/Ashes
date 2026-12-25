using System.Runtime.CompilerServices;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A reference-counted closure handed to a call whose result is itself a closure (a generic
    // identity, `same(mk(n))`) may come back as that result, so the caller cannot release it after
    // the call, and an arena-tracked binding of the result releases nothing. The reference waits in
    // an owned slot, released once the function's result or the loop's successors hold references
    // of their own, as a handed-over argument of any other type does; a callee that adopted it
    // consumed it, so the slot is left empty (`GRC_NO_HANDEDCLOSUREARGSLOT`).
    private static bool HandedOverClosureArgumentSlotEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDCLOSUREARGSLOT") is null;

    // The owned slots parked for handed-over closure arguments.
    private readonly HashSet<GeneralRcOwnedSlot> _parkedClosureArgumentSlots = new(ReferenceEqualityComparer.Instance);

    private bool ParksHandedOverClosureArgument
        => HandedOverClosureArgumentSlotEnabled && !_inCoroutineBody;

    // Inside a loop the parked closure slot is stored again by every iteration, and the closure an
    // earlier iteration parked (handed on as a successor, `go(i - 1)(same(mk(i)))`) was overwritten
    // unreleased. The slot's earlier value becomes a predecessor, released at the back edge where
    // no successor can name it, as any other owned slot's (`GRC_NO_PARKEDCLOSUREPREDECESSOR`). Any
    // other parked argument (the list a let-bound stage `renderer(makeCases(n))` keeps, the stage
    // applied for a closure the loop conses onto its accumulator) is overwritten the same way, and
    // its earlier value becomes an ordinary predecessor, released at the back edge where no
    // successor can reach it (`GRC_NO_PARKEDSTAGEARGUMENTPREDECESSOR`).
    private int ParkedClosurePredecessorSlot(int ownedSlot, TypeRef valueType)
        => valueType is TypeRef.TFun
            ? ParksHandedOverClosureArgument
                && Environment.GetEnvironmentVariable("GRC_NO_PARKEDCLOSUREPREDECESSOR") is null
                    ? SaveGeneralRcOwnedPredecessor(ownedSlot, parksClosure: true)
                    : -1
            : Environment.GetEnvironmentVariable("GRC_NO_PARKEDSTAGEARGUMENTPREDECESSOR") is null
                ? SaveGeneralRcOwnedPredecessor(ownedSlot, parkedArgumentType: valueType)
                : -1;

    // The predecessors of parked closure slots: released only by EmitParkedClosurePredecessorDrop.
    private readonly HashSet<GeneralRcOwnedSlot> _parkedClosurePredecessors = new(ReferenceEqualityComparer.Instance);

    private void NoteParkedClosurePredecessor(int predecessorSlot)
    {
        if (predecessorSlot >= 0 && _generalRcOwnedSlots[^1].Type is TypeRef.TFun)
        {
            _parkedClosurePredecessors.Add(_generalRcOwnedSlots[^1]);
            NoteParkedClosureLinkSlot(_generalRcOwnedSlots[^1]);
        }
    }

    // At the back edge the earlier iteration's parked closure is released only where no successor
    // can name it: every successor whose type may hold a closure is a function value that, at run
    // time, is not the predecessor and is the closure this iteration parked, a counted closure
    // owning its captures (it has a dropper), so it holds a reference of its own to whatever it
    // captured. Any other successor that may hold a closure leaves the predecessor unreleased, and
    // so does a predecessor this iteration parked again (`same(a)` with `a` the earlier closure).
    private bool TryEmitParkedClosurePredecessorDrop(PendingTcoReset info, GeneralRcOwnedSlot predecessor, bool successorsNormalized)
    {
        if (!_parkedClosurePredecessors.Contains(predecessor))
        {
            return false;
        }

        if (ParkedClosureSuccessorsToCompare(info, successorsNormalized) is not { } successors)
        {
            return true;
        }

        string keptLabel = NewLabel("rc_parked_closure_predecessor_kept");
        int predecessorTemp = NewTemp();
        Emit(new IrInst.LoadLocal(predecessorTemp, predecessor.Slot));
        int parkedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(parkedTemp, predecessor.Origin));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int reparkedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(reparkedTemp, parkedTemp, predecessorTemp));
        Emit(new IrInst.JumpIfFalse(reparkedTemp, keptLabel));
        foreach (int successorTemp in successors)
        {
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, successorTemp, predecessorTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, keptLabel));
            int parkedSuccessorTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(parkedSuccessorTemp, successorTemp, parkedTemp));
            Emit(new IrInst.JumpIfFalse(parkedSuccessorTemp, keptLabel));
        }

        if (successors.Count > 0)
        {
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, parkedTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(presentTemp, keptLabel));
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, parkedTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, keptLabel));
            int dropperTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(dropperTemp, parkedTemp, 24));
            int hasDropperTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(hasDropperTemp, dropperTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(hasDropperTemp, keptLabel));
        }

        EmitGeneralRcOwnedSlotDrops([predecessor]);
        Emit(new IrInst.Label(keptLabel));
        return true;
    }

    // The function successors the guard compares with the predecessor at run time, or null when a
    // successor may hold a closure without being a function value. A function successor in a
    // normalized reference-counted position holds a reference of its own and needs no comparison.
    private List<int>? ParkedClosureSuccessorsToCompare(PendingTcoReset info, bool successorsNormalized)
    {
        List<int> successors = [];
        for (int index = 0; index < info.ArgTypes.Length && index < info.ArgTemps.Length; index++)
        {
            TypeRef argumentType = Prune(info.ArgTypes[index]);
            if (!TypeMayHoldClosure(argumentType)
                || argumentType is TypeRef.TFun && SuccessorHoldsOwnClosureReference(info, index, successorsNormalized)
                || argumentType is TypeRef.TFun && SuccessorClosureNamesNoClosureBare(info, index)
                || argumentType is TypeRef.TFun && IsParkFreeClosureSuccessor(info, index))
            {
                continue;
            }

            if (argumentType is not TypeRef.TFun || info.ArgTemps[index] < 0)
            {
                return null;
            }

            successors.Add(info.ArgTemps[index]);
        }

        return successors;
    }

    // At the return the earlier iteration's parked closure may still be live: a loop exit returns
    // a closure parameter (`then b`, the closure parked two iterations back) or a value built from
    // one. The predecessor is released by the return only behind a function result that, at run
    // time, is a counted closure owning its captures (it has a dropper) and is not the predecessor;
    // the predecessor itself as the result takes the slot's reference over, and any other result
    // that may hold a closure leaves the slot unreleased (emptied, a leak at worst).
    private void SettleParkedClosurePredecessorsAtReturn(int resultTemp, TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        SettleParkedClosureLinksAtReturn(resultTemp, pruned);
        if (!TypeMayHoldClosure(pruned))
        {
            return;
        }

        foreach (GeneralRcOwnedSlot predecessor in _generalRcOwnedSlots)
        {
            if (!_parkedClosurePredecessors.Contains(predecessor))
            {
                continue;
            }

            string releasedLabel = NewLabel("rc_parked_closure_predecessor_released_at_return");
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            if (pruned is TypeRef.TFun)
            {
                string emptiedLabel = NewLabel("rc_parked_closure_predecessor_emptied_at_return");
                int predecessorTemp = NewTemp();
                Emit(new IrInst.LoadLocal(predecessorTemp, predecessor.Slot));
                int differsTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(differsTemp, resultTemp, predecessorTemp));
                Emit(new IrInst.JumpIfFalse(differsTemp, emptiedLabel));
                int presentTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(presentTemp, resultTemp, zeroTemp));
                Emit(new IrInst.JumpIfFalse(presentTemp, emptiedLabel));
                int countedTemp = NewTemp();
                Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
                Emit(new IrInst.JumpIfFalse(countedTemp, emptiedLabel));
                int dropperTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(dropperTemp, resultTemp, 24));
                int noDropperTemp = NewTemp();
                Emit(new IrInst.CmpIntEq(noDropperTemp, dropperTemp, zeroTemp));
                Emit(new IrInst.JumpIfFalse(noDropperTemp, releasedLabel));
                Emit(new IrInst.Label(emptiedLabel));
            }

            Emit(new IrInst.StoreLocal(predecessor.Slot, zeroTemp));
            Emit(new IrInst.Label(releasedLabel));
        }
    }

    private void NoteParkedClosureArgumentSlot(GeneralRcOwnedSlot owned)
    {
        if (owned.Type is TypeRef.TFun)
        {
            _parkedClosureArgumentSlots.Add(owned);
        }
    }

    // A reference-counted result taken over as the caller's own (EmitStageClosureResultCopy) that
    // is the very closure a parked slot holds has no reference of its own: the slot's reference
    // moves to it, so the slot is emptied and its release at the return skips it. Left in the slot,
    // the release freed the closure the caller was handed.
    // So does any owned slot holding a closure: RetainBorrowedClosureStageResult takes no reference
    // for a result an owned slot holds, and the slot is released behind the copy (`let h : Int ->
    // (Int, Str) = pairUp in h`, the slot holding the constrained function's applied counted copy,
    // GRC_NO_OWNEDCLOSURESLOTMOVEDTORESULT).
    private void MoveParkedClosureSlotsHeldByResult(int resultTemp, bool answersCaller = false)
    {
        bool everyClosureSlot = Environment.GetEnvironmentVariable("GRC_NO_OWNEDCLOSURESLOTMOVEDTORESULT") is null;
        // Two slots may hold the closure, each by a reference of its own: the first gives the result
        // its one, and the other is released with its slot.
        string? movedLabel = answersCaller && BorrowedClosureResultAnswerEnabled ? NewLabel("rc_parked_closure_moved") : null;
        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots)
        {
            if (!_parkedClosureArgumentSlots.Contains(owned) && !(everyClosureSlot && Prune(owned.Type) is TypeRef.TFun))
            {
                continue;
            }

            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, owned.Slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, resultTemp));
            string keptLabel = NewLabel("rc_parked_closure_kept");
            Emit(new IrInst.JumpIfFalse(sameTemp, keptLabel));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            if (answersCaller)
            {
                // The slot's reference is the result's now: a caller that asks is told so.
                AnswerCallerWithClosureCopy();
                NoteClosureParameterSlotMovedToResult(owned.Slot);
            }

            if (movedLabel is not null)
            {
                Emit(new IrInst.Jump(movedLabel));
            }

            Emit(new IrInst.Label(keptLabel));
        }

        if (movedLabel is not null)
        {
            Emit(new IrInst.Label(movedLabel));
        }
    }

    // A slot of its own, set when the reference kept beside a loop's closure parameter went to the
    // loop's result, by function body.
    private readonly ConditionalWeakTable<List<IrInst>, StrongBox<int>> _closureParameterMovedToResultSlots = [];

    // A closure parameter with an owned slot beside it that is placed counted once the body is lowered
    // (`loop(i + 1)(n)(cl(tx(i)))`) has two references: the slot's and the parameter's. A loop
    // answering the parameter in one of its exits (`if i == 1 then st else cl(st(Unit))`) handed the
    // slot's reference over with the result and the parameter's as well. The result takes one: with
    // the slot's gone, the exit releases the parameter's (GRC_NO_ONECLOSUREREFERENCEPERRESULT).
    private void NoteClosureParameterSlotMovedToResult(int ownedSlot)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ONECLOSUREREFERENCEPERRESULT") is not null
            || !_ownedClosureLoopParameters.Values.Any(placed => placed.Exists(parameter => parameter.OwnedSlot == ownedSlot)))
        {
            return;
        }

        NoteResultHoldsItsReference();
    }

    private void NoteResultHoldsItsReference()
    {
        int movedSlot = _closureParameterMovedToResultSlots.GetValue(_inst, _ => new StrongBox<int>(NewLocal())).Value;
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(movedSlot, oneTemp));
    }

    // Whether a parameter's reference already left with the result, as the exit's drops begin: set
    // when the reference beside it did. A local is empty until it is stored.
    private void EmitTransferSelectedStart(int transferSelectedSlot, int zeroTemp)
    {
        int startTemp = zeroTemp;
        if (_closureParameterMovedToResultSlots.TryGetValue(_inst, out StrongBox<int>? movedSlot))
        {
            startTemp = NewTemp();
            Emit(new IrInst.LoadLocal(startTemp, movedSlot.Value));
        }

        Emit(new IrInst.StoreLocal(transferSelectedSlot, startTemp));
    }
}
