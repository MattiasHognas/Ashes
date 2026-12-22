namespace Ashes.Semantics;

/// <summary>
/// A known call's counted closure passed straight on to a call that returns a value holding a
/// closure (<c>n |> keepClosure |> app |> show</c>, <c>keepClosure</c> returning a closure over a
/// record with a function field). The closure's own type is not admitted to counted data, so it gets
/// no owned slot, and the handed-over release skips every closure: a callee that did not adopt it
/// left the closure, its environment and the captured value to nobody, once per call. A result the
/// callee handed over whole holds references of its own to every counted part, so on that path the
/// closure is released right behind the call. A result not handed over may point into the closure's
/// environment, and the closure stays as it was (GRC_NO_CLOSUREARGUMENTBEHINDHANDEDOVERRESULT).
/// </summary>
public sealed partial class Lowering
{
    private static bool ClosureArgumentBehindHandedOverResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREARGUMENTBEHINDHANDEDOVERRESULT") is null;

    // The owned slot the call being finished keeps its handed-over result in, empty at run time when
    // the callee handed nothing over; -1 when the call keeps none.
    private int _keptCallResultSlot = -1;

    private void ReleaseClosureArgumentBehindHandedOverResult(int temp, TypeRef valueType, int adoptionFlagTemp)
    {
        if (!ClosureArgumentBehindHandedOverResultEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _keptCallResultSlot < 0
            || valueType is not TypeRef.TFun
            || (HandedCountedClosureSlotRuleEnabled && IsClosureDataAdmissible(valueType))
            || !IsKnownCallCountedResult(temp))
        {
            return;
        }

        string keptLabel = NewLabel("closure_argument_kept");
        string notAdoptedLabel = NewLabel("closure_argument_not_adopted");
        Emit(new IrInst.JumpIfFalse(adoptionFlagTemp, notAdoptedLabel));
        Emit(new IrInst.Jump(keptLabel));
        Emit(new IrInst.Label(notAdoptedLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, _keptCallResultSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, resultTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, keptLabel));
        Emit(new IrInst.RcDrop(temp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(keptLabel));
    }

    // A counted value a known call produced, which nothing but the call's caller holds.
    private bool IsKnownCallCountedResult(int temp)
        => !IsNotedFunctionTemp(_inlinedCallResultTemps, temp)
            && _tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
            && fact is
            {
                Representation: LoweredTempRepresentation.RuntimeRc,
                Ownership: LoweredTempOwnershipKind.NewlyProduced,
                Reason: LoweredTempOwnershipReason.KnownCallResult,
            };
}
