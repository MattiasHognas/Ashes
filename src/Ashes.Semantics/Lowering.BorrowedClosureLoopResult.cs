namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop's reference-counted closure slot starts inactive when the first iteration's closure is
    // the caller's, and a loop that runs no iteration returns that closure: the caller takes the
    // result as a counted closure of its own, reclaims the window it built the argument in and
    // releases the result. The exit hands over a reference of its own instead: a retain when the
    // closure is counted, a copy onto the counted heap when it is an arena closure
    // (GRC_NO_BORROWEDCLOSURELOOPRESULT).
    private int OwnBorrowedClosureLoopResult(TcoContext? tco, int bodyTemp, TypeRef bodyType, bool bodyRuntimeManaged)
    {
        if (tco is null
            || !bodyRuntimeManaged
            || !GeneralRcEnabled
            || Prune(bodyType) is not TypeRef.TFun
            || Environment.GetEnvironmentVariable("GRC_NO_BORROWEDCLOSURELOOPRESULT") is not null)
        {
            return bodyTemp;
        }

        int resultSlot = -1;
        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            if (!tco.IsRuntimeManagedClosureSlot(slot)
                || !tco.RuntimeManagedClosureActiveSlots.TryGetValue(slot, out int activeSlot))
            {
                continue;
            }

            if (resultSlot < 0)
            {
                resultSlot = NewLocal();
                Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
            }

            EmitOwnedReferenceWhenBorrowedParameter(slot, activeSlot, bodyTemp, resultSlot);
        }

        if (resultSlot < 0)
        {
            return bodyTemp;
        }

        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        if (IsRuntimeManagedResultTemp(bodyTemp))
        {
            MarkRuntimeManagedTemp(resultTemp);
        }

        return resultTemp;
    }

    private void EmitOwnedReferenceWhenBorrowedParameter(int slot, int activeSlot, int bodyTemp, int resultSlot)
    {
        int parameterTemp = NewTemp();
        Emit(new IrInst.LoadLocal(parameterTemp, slot));
        int matchesTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(matchesTemp, parameterTemp, bodyTemp));
        int activeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int inactiveTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(inactiveTemp, activeTemp, zeroTemp));
        int borrowedTemp = NewTemp();
        Emit(new IrInst.AndInt(borrowedTemp, matchesTemp, inactiveTemp));
        string ownedLabel = NewLabel("rc_closure_loop_result_owned");
        Emit(new IrInst.JumpIfFalse(borrowedTemp, ownedLabel));
        int ownedTemp = EmitReferenceOrCopy(bodyTemp, () =>
        {
            int copyTemp = NewTemp();
            Emit(new IrInst.CopyOutClosure(copyTemp, bodyTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
            return copyTemp;
        });
        Emit(new IrInst.StoreLocal(resultSlot, ownedTemp));
        Emit(new IrInst.Label(ownedLabel));
    }
}
