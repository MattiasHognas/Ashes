namespace Ashes.Semantics;

/// <summary>
/// `loop(i + 1)(n)(step(i)(st))` with `let step i st = st`: the call answers the closure it was
/// lent. The owned slot of a closure parameter takes a call's counted result for a reference the
/// call brought, but a callee that takes no reference to its argument hands the argument back
/// without one: in the loop's first round the slot owned the reference the loop's caller holds, and
/// both released it. Told at run time: the result is the call's own argument, or a closure
/// parameter of the round, and the call was not handed a reference to it. The slot then takes one of
/// its own (<c>GRC_NO_CLOSUREHANDEDBACKRETAINED</c>).
/// </summary>
public sealed partial class Lowering
{
    // The local that is one when the call answering the parameter's successor handed a closure back
    // it holds no reference to; -1 when the successor is no call's result.
    private int EmitCallHandedClosureBack(PendingTcoReset info, OwnedClosureParameter parameter, List<OwnedClosureParameter> placed)
    {
        int resultTemp = SuccessorBeforeItsCopyOverReplacedParameter(info.ArgTemps[parameter.Ordinal]);
        (int Argument, int Flag)? call = DefinitionOf(resultTemp) switch
        {
            IrInst.CallKnown known => (known.ArgTemp, known.RuntimeManagedArgumentFlagTemp),
            IrInst.CallClosure closure => (closure.ArgTemp, closure.RuntimeManagedArgumentFlagTemp),
            _ => null,
        };
        if (call is not { } handed || Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHANDEDBACKRETAINED") is not null)
        {
            return -1;
        }

        int isArgumentTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(isArgumentTemp, resultTemp, handed.Argument));
        int handedBackTemp = isArgumentTemp;
        foreach (OwnedClosureParameter other in placed.Where(other => other.Ordinal < info.OldRuntimeParamTemps.Length))
        {
            int isParameterTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(isParameterTemp, resultTemp, info.OldRuntimeParamTemps[other.Ordinal]));
            int eitherTemp = NewTemp();
            Emit(new IrInst.OrInt(eitherTemp, handedBackTemp, isParameterTemp));
            handedBackTemp = eitherTemp;
        }

        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, handedBackTemp));
        if (handed.Flag < 0)
        {
            return slot;
        }

        // The argument was retained for the callee, which hands that reference back with it.
        string doneLabel = NewLabel("closure_handed_back_done");
        Emit(new IrInst.JumpIfFalse(isArgumentTemp, doneLabel));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int retainedTemp = NewTemp();
        Emit(new IrInst.AndInt(retainedTemp, handed.Flag, oneTemp));
        int notRetainedTemp = NewTemp();
        Emit(new IrInst.XorInt(notRetainedTemp, retainedTemp, oneTemp));
        Emit(new IrInst.StoreLocal(slot, notRetainedTemp));
        Emit(new IrInst.Label(doneLabel));
        return slot;
    }

    private void EmitRetainOfClosureHandedBack(int successorTemp, int handedBackSlot)
    {
        string ownLabel = NewLabel("closure_not_handed_back");
        int handedBackTemp = NewTemp();
        Emit(new IrInst.LoadLocal(handedBackTemp, handedBackSlot));
        Emit(new IrInst.JumpIfFalse(handedBackTemp, ownLabel));
        Emit(new IrInst.RcDup(NewTemp(), successorTemp, RuntimeManaged: true));
        Emit(new IrInst.Label(ownLabel));
    }
}
