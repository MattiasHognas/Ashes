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
        if (tco is null
            || !GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_STOREDCLOSURELOOPPARAM") is not null)
        {
            return;
        }

        Expr body = GetInnermostBody(lam);
        for (int ordinal = 0; ordinal < tco.ParamNames.Count && ordinal < tco.ParamSlots.Count; ordinal++)
        {
            int slot = tco.ParamSlots[ordinal];
            string name = tco.ParamNames[ordinal];
            if (!tco.IsRuntimeManagedClosureSlot(slot)
                || !tco.RuntimeManagedClosureActiveSlots.TryGetValue(slot, out int activeSlot)
                || CountNameOccurrences(body, name) <= CountCalledOrReturnedOccurrences(body, name, tail: true))
            {
                continue;
            }

            // The slot's flag is first stored at the loop's entry; the reference is taken behind it.
            int entryStore = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == activeSlot);
            if (entryStore < 0)
            {
                continue;
            }

            int generatedStart = _inst.Count;
            EmitStoredClosureLoopParameterEntryReference(slot, activeSlot);
            List<IrInst> generated = _inst.GetRange(generatedStart, _inst.Count - generatedStart);
            _inst.RemoveRange(generatedStart, generated.Count);
            _inst.InsertRange(entryStore + 1, generated);
        }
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

    private void EmitStoredClosureLoopParameterEntryReference(int slot, int activeSlot)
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
        int ownedTemp = EmitReferenceOrCopy(sourceTemp, () =>
        {
            int copyTemp = NewTemp();
            Emit(new IrInst.CopyOutClosure(copyTemp, sourceTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
            return copyTemp;
        });
        Emit(new IrInst.StoreLocal(slot, ownedTemp));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(activeSlot, oneTemp));
        Emit(new IrInst.Label(ownedLabel));
    }
}
