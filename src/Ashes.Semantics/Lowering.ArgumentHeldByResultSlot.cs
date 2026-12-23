namespace Ashes.Semantics;

// A closure a call returned, passed straight on as an argument (`use(mk(1))`). Asked for its result
// whole, `mk` hands the one reference over and the caller keeps it in an owned slot released at the
// function's end. As a value just produced it also counted as the call's own argument, released
// behind the call or adopted by the callee: one reference with two owners. Which holds it is known
// only when the program runs, since a callee may return the closure without handing it over. A slot
// that holds it stays the owner, and gives it up only to a callee that adopted it; behind an empty
// slot the argument is settled as any other (GRC_NO_ARGUMENTHELDBYRESULTSLOT).
public sealed partial class Lowering
{
    private static bool ArgumentHeldByResultSlotEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTHELDBYRESULTSLOT") is null;

    // The argument being settled behind its empty slot.
    private int _settledSlotArgumentTemp = -1;

    // Settles each argument a result slot may hold through `settle`, and returns the others.
    private IReadOnlyList<ConsumedRuntimeArgument> SettleArgumentsHeldByResultSlots(
        IReadOnlyList<ConsumedRuntimeArgument> arguments,
        Action<IReadOnlyList<ConsumedRuntimeArgument>> settle)
    {
        if (!ArgumentHeldByResultSlotEnabled || !GeneralRcEnabled || !arguments.Any(IsHeldByResultSlot))
        {
            return arguments;
        }

        List<ConsumedRuntimeArgument> others = [];
        foreach (ConsumedRuntimeArgument argument in arguments)
        {
            if (!IsHeldByResultSlot(argument))
            {
                others.Add(argument);
                continue;
            }

            int slot = _handedOverClosureResultSlots[(_inst, argument.Temp)];
            string emptyLabel = NewLabel("argument_result_slot_empty");
            string doneLabel = NewLabel("argument_result_slot_done");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, slot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, argument.Temp));
            Emit(new IrInst.JumpIfFalse(sameTemp, emptyLabel));
            if (argument.AdoptionFlagTemp >= 0)
            {
                Emit(new IrInst.JumpIfFalse(argument.AdoptionFlagTemp, doneLabel));
                Emit(new IrInst.StoreLocal(slot, zeroTemp));
            }

            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(emptyLabel));
            int saved = _settledSlotArgumentTemp;
            _settledSlotArgumentTemp = argument.Temp;
            settle([argument]);
            _settledSlotArgumentTemp = saved;
            Emit(new IrInst.Label(doneLabel));
        }

        return others;
    }

    // An inlined helper's argument is released behind the body whatever the slot holds, so the slot
    // gives the closure up there.
    private void TakeReleasedArgumentFromResultSlot(int argumentTemp)
    {
        if (ArgumentHeldByResultSlotEnabled)
        {
            TakeClosureFromHandedOverResultSlot(argumentTemp);
        }
    }

    private bool IsHeldByResultSlot(ConsumedRuntimeArgument argument)
        => argument.Temp != _settledSlotArgumentTemp
            && Prune(argument.Type) is TypeRef.TFun
            && _handedOverClosureResultSlots.ContainsKey((_inst, argument.Temp));
}
