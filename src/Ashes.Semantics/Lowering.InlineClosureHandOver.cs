using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure a callee handed over whole, stored where the call stands into something a loop's
// successor keeps (`keep(i - 1)(over(g)(xs) :: fs)`, `(over(g)(xs), i) :: fs`, a record's field): the
// loop's owned slot released the closure one iteration later, since no name of the slot reaches a
// successor, while the arena cell still held it. A list cell, a tuple or a constructor's cell stores
// the closure's arena copy instead, running the twin of its label, and the slot's reference is
// released at once; without a copy the cell keeps the closure and the slot forgets it. Any other
// holder keeps the closure from release at the back edge (GRC_NO_INLINECLOSUREHANDOVER).
public sealed partial class Lowering
{
    private static bool InlineClosureHandOverEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INLINECLOSUREHANDOVER") is null;

    // The call result each loop slot keeps when the callee handed its closure over, per body.
    private readonly Dictionary<List<IrInst>, Dictionary<int, int>> _loopKeptClosureResults = new(ReferenceEqualityComparer.Instance);

    private void NoteLoopKeptClosureResult(GeneralRcOwnedSlot owned, int resultTemp)
    {
        if (!InlineClosureHandOverEnabled || owned.Loop is null || Prune(owned.Type) is not TypeRef.TFun)
        {
            return;
        }

        if (!_loopKeptClosureResults.TryGetValue(_inst, out Dictionary<int, int>? results))
        {
            results = [];
            _loopKeptClosureResults[_inst] = results;
        }

        results[owned.Slot] = resultTemp;
    }

    private LoweredValue SettleInlineClosureHandOver(Expr source, LoweredValue element)
    {
        LoweredValue stored = SettleKeptClosureResult(source, element);
        NoteClosureBorrowedByJoinArm(source, element, stored);
        return stored;
    }

    // The value an arena cell stores for a closure that may be one an owned slot of the loop keeps.
    // Which arm of a join ran is known only at run time, so a slot is settled only when it holds the
    // value stored.
    private LoweredValue SettleKeptClosureResult(Expr source, LoweredValue element)
    {
        if (!InlineClosureHandOverEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || source is Expr.Var or Expr.QualifiedVar
            || !_loopKeptClosureResults.TryGetValue(_inst, out Dictionary<int, int>? results)
            || ResolveTypeDeep(element.Type) is not TypeRef.TFun function
            || ContainsUnresolvedLayoutType(function, []))
        {
            return element;
        }

        int elementSlot = -1;
        int parkedSlot = -1;
        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots.Where(owned => !owned.Predecessor
            && owned.Binders is not { Count: > 0 }
            && results.TryGetValue(owned.Slot, out int resultTemp)
            && ReachesThroughJoins(element.Temp, resultTemp)).ToList())
        {
            if (elementSlot < 0)
            {
                elementSlot = NewLocal();
                Emit(new IrInst.StoreLocal(elementSlot, element.Temp));
                parkedSlot = NewParkedClosureSlot();
            }

            EmitSettledClosureHandOver(owned.Slot, elementSlot, element.Temp, function, parkedSlot);
        }

        if (elementSlot < 0)
        {
            return element;
        }

        int settledTemp = NewTemp();
        Emit(new IrInst.LoadLocal(settledTemp, elementSlot));
        NoteParkedClosureSlot(settledTemp, parkedSlot);
        return CreateLoweredValue(settledTemp, element.Type);
    }

    // A constructor's or a record's arena cell written in the self call's arguments
    // (`holders(i - 1)(g)(Holder(run = over(g)(xs), tag = i) :: fs)`) stores such a closure as a list
    // cell does: kept from release at the back edge and nothing else, the slot was overwritten by the
    // next iteration's closure (GRC_NO_INLINECLOSUREINCELL).
    private void SettleInlineClosureFields(IReadOnlyList<Expr> arguments, List<int> argumentTemps, IReadOnlyList<TypeRef> argumentTypes, bool counted)
    {
        if (counted
            || !_loweringTcoBackEdgeArguments
            || Environment.GetEnvironmentVariable("GRC_NO_INLINECLOSUREINCELL") is not null)
        {
            return;
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            argumentTemps[index] = SettleInlineClosureHandOver(arguments[index], CreateLoweredValue(argumentTemps[index], argumentTypes[index])).Temp;
        }
    }

    private void EmitSettledClosureHandOver(int ownedSlot, int elementSlot, int elementTemp, TypeRef.TFun function, int parkedSlot)
    {
        string otherLabel = NewLabel("inline_closure_not_handed_over");
        int keptTemp = NewTemp();
        Emit(new IrInst.LoadLocal(keptTemp, ownedSlot));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, keptTemp, elementTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
        Emit(new IrInst.StoreLocal(elementSlot, EmitFreshClosureArenaCopy(elementTemp, function, parkedSlot: parkedSlot)));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        Emit(new IrInst.Label(otherLabel));
    }

    // Whether a successor that takes no references of its own still holds a closure no name was bound
    // to: an earlier iteration's went into the successors the same way as this one's does.
    private bool UnnamedClosureReachesSuccessor(PendingTcoReset info, GeneralRcOwnedSlot predecessor, bool successorsNormalized)
    {
        if (!InlineClosureHandOverEnabled
            || predecessor.Origin < 0
            || predecessor.Binders is { Count: > 0 }
            || Prune(predecessor.Type) is not TypeRef.TFun)
        {
            return false;
        }

        for (int index = 0; index < info.ArgTemps.Length; index++)
        {
            if (!CanArenaReset(Prune(info.ArgTypes[index]))
                && !(successorsNormalized && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc)
                && !SuccessorIsTheKeptClosure(info, index, predecessor.Origin)
                && (!info.PassThrough[index] && LocalSlotsReachingTemp(info.ArgTemps[index]).Contains(predecessor.Origin)
                    || SuccessorHoldsClosureOfAnotherBackEdge(info, index, predecessor.Origin)))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the temp is all the slot ever keeps. Read from the instructions: the back edge is
    // emitted into a list of its own, which _loopKeptClosureResults does not know.
    private bool KeepsOnlyValue(int slot, int temp)
    {
        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>()
            .Where(store => store.Slot == slot && DefinitionOf(store.Source) is not IrInst.LoadConstInt { Value: 0 })];
        return stores.Count > 0 && stores.TrueForAll(store => store.Source == temp);
    }

    // A successor that is this iteration's closure itself (`hold(i - 1)(f(i))`) replaces the earlier
    // one instead of holding it, so the earlier closure is judged by what the successors name, like
    // any other value: kept here, it was released only after the last iteration, and every one before
    // it by nobody (GRC_NO_REPLACEDCLOSURESUCCESSOR). A join may still yield the earlier closure.
    private bool SuccessorIsTheKeptClosure(PendingTcoReset info, int index, int originSlot)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_REPLACEDCLOSURESUCCESSOR") is not null
            || Prune(info.ArgTypes[index]) is not TypeRef.TFun)
        {
            return false;
        }

        int temp = info.ArgTemps[index];
        while (DefinitionOf(temp) is IrInst.Borrow borrow)
        {
            temp = borrow.SourceTemp;
        }

        // The loop may use the call's result itself, beside the slot keeping it.
        return DefinitionOf(temp) is IrInst.LoadLocal load && load.Slot == originSlot
            || KeepsOnlyValue(originSlot, temp);
    }
}
