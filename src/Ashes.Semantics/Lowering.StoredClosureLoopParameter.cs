using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop's reference-counted closure slot starts inactive when the first iteration's closure is
    // the caller's, which may be an arena closure. Calling it and returning it are right either
    // way, but a body that stores the parameter (in a tuple, a record, a list cell, a closure's
    // environment) retains it as a counted value: the counted cell then pointed at the caller's
    // arena closure, and the caller reclaimed it. Such a loop takes a reference of its own at
    // entry, a retain of a counted closure or a copy of an arena one onto the counted heap, as a
    // loop normalizes any other counted parameter (GRC_NO_STOREDCLOSURELOOPPARAM).
    private void SpliceStoredClosureLoopParameterEntryReferences(Expr.Lambda lam, TcoContext? tco)
    {
        if (tco is null || !ClosureSlotRulesApply)
        {
            return;
        }

        bool takesReference = RuleSwitches.STOREDCLOSURELOOPPARAM;
        bool savesEntryValue = RuleSwitches.BORROWEDCLOSURELOOPRESULT;
        Expr body = GetInnermostBody(lam);
        for (int ordinal = 0; ordinal < tco.ParamNames.Count && ordinal < tco.ParamSlots.Count; ordinal++)
        {
            int slot = tco.ParamSlots[ordinal];
            string name = tco.ParamNames[ordinal];
            if (!tco.IsRuntimeManagedClosureSlot(slot)
                || !tco.RuntimeManagedClosureActiveSlots.TryGetValue(slot, out int activeSlot))
            {
                continue;
            }

            // The slot's flag is first stored at the loop's entry; the entry code goes behind it.
            int entryStore = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == activeSlot);
            if (entryStore < 0)
            {
                continue;
            }

            int generatedStart = _inst.Count;
            if (savesEntryValue)
            {
                SaveClosureLoopEntryValue(tco, slot);
            }

            if (takesReference && CountNameOccurrences(body, name) > CountCalledOrReturnedOccurrences(body, name, tail: true))
            {
                EmitStoredClosureLoopParameterEntryReference(tco, slot, activeSlot, tco.ParamTypes[ordinal]);
            }

            List<IrInst> generated = _inst.GetRange(generatedStart, _inst.Count - generatedStart);
            _inst.RemoveRange(generatedStart, generated.Count);
            _inst.InsertRange(entryStore + 1, generated);
        }
    }

    // The closure a counted closure slot held when the loop was entered: the caller's.
    private readonly Dictionary<(TcoContext Tco, int Slot), int> _closureLoopEntryValueSlots = [];

    private void SaveClosureLoopEntryValue(TcoContext tco, int slot)
    {
        int entryValueSlot = NewLocal();
        int entryValueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(entryValueTemp, slot));
        Emit(new IrInst.StoreLocal(entryValueSlot, entryValueTemp));
        _closureLoopEntryValueSlots[(tco, slot)] = entryValueSlot;
    }

    // The occurrences of a name as the callee of an application or as the function's result.
    private static int CountCalledOrReturnedOccurrences(Expr expression, string name, bool tail)
    {
        switch (expression)
        {
            case Expr.Var variable:
                return tail && string.Equals(variable.Name, name, StringComparison.Ordinal) ? 1 : 0;
            case Expr.Call { Func: Expr.Var callee } call when string.Equals(callee.Name, name, StringComparison.Ordinal):
                return 1 + CountCalledOrReturnedOccurrences(call.Arg, name, tail: false);
            case Expr.If conditional:
                return CountCalledOrReturnedOccurrences(conditional.Cond, name, tail: false)
                    + CountCalledOrReturnedOccurrences(conditional.Then, name, tail)
                    + CountCalledOrReturnedOccurrences(conditional.Else, name, tail);
            case Expr.Let let:
                return CountCalledOrReturnedOccurrences(let.Value, name, tail: false)
                    + CountCalledOrReturnedOccurrences(let.Body, name, tail);
            default:
                int count = 0;
                foreach (Expr child in EnumerateChildren(expression))
                {
                    count += CountCalledOrReturnedOccurrences(child, name, tail: false);
                }

                return count;
        }
    }

    // The copy of a closure whose type is kept out of counted data may read captures in the region the
    // caller made the closure in. The caller keeps that region for as long as this call and its result,
    // which it takes for the arena closure it passed. The loop's own reset goes back to the mark it took
    // behind the copy, and it resets only where each back edge hands on the entry closures: one made in
    // a round keeps every round's region.
    private int EmitCountedClosureCopy(int sourceTemp, TypeRef closureType)
    {
        int copyTemp = NewTemp();
        Emit(ClosureResultCopy(copyTemp, sourceTemp, closureType));
        return copyTemp;
    }

    private void EmitStoredClosureLoopParameterEntryReference(TcoContext tco, int slot, int activeSlot, TypeRef closureType)
    {
        int activeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
        string ownedLabel = NewLabel("rc_closure_param_owned");
        string takeLabel = NewLabel("rc_closure_param_take");
        Emit(new IrInst.JumpIfFalse(activeTemp, takeLabel));
        Emit(new IrInst.Jump(ownedLabel));
        Emit(new IrInst.Label(takeLabel));
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, slot));
        // A parallel worker takes no reference to a closure another thread may own.
        int ownedTemp = CanTestRepresentation
            ? EmitReferenceOrCopy(sourceTemp, () => NoteClosureLoopEntryCopy(tco, slot, EmitCountedClosureCopy(sourceTemp, closureType)))
            : NoteClosureLoopEntryCopy(tco, slot, EmitCountedClosureCopy(sourceTemp, closureType));
        Emit(new IrInst.StoreLocal(slot, ownedTemp));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(activeSlot, oneTemp));
        Emit(new IrInst.Label(ownedLabel));
    }
}
