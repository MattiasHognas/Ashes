namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A function whose result is a reference-counted closure it made itself (a constrained
    // function's stage returning `given (x) -> ...` over a part of a fresh tuple, say) returned it
    // as it is, and a caller asking for the whole result copied it and left the original, with the
    // references its environment holds, behind. Asked, the function copies the closure itself,
    // releases the original behind the copy and hands the copy over; a copy sharing the original's
    // captures is declined and the closure returned as before.
    private static bool FreshClosureResultHandOverEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHCLOSURERESULTHANDOVER") is null;

    private int HandOverFreshClosureResult(int resultTemp, TypeRef resultType)
    {
        bool besideNullArm = false;
        if (!FreshClosureResultHandOverEnabled
            || !TupleResultPartsEnabled
            || !WholeResultHandOverEnabled
            || _inCoroutineBody
            || resultType is not TypeRef.TFun
            || !(IsFreshRuntimeManagedClosure(resultTemp, 0) || IsFreshClosureBesideNullArm(resultTemp, out besideNullArm)))
        {
            return resultTemp;
        }

        string? unnormalized = FreshClosureWithoutNormalizerEnabled ? FreshClosureWithoutNormalizer(resultTemp, 0) : null;
        if (unnormalized is not null && !OwnsEveryCaptureOfFreshClosure(unnormalized))
        {
            return resultTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string keepLabel = NewLabel("fresh_closure_result_not_requested");
        if (besideNullArm)
        {
            EmitJumpIfNullClosureResult(resultTemp, keepLabel);
        }

        EmitJumpUnlessTuplePartsRequested(keepLabel);
        if (unnormalized is null)
        {
            int copyTemp = NewTemp();
            Emit(new IrInst.CopyOutClosure(copyTemp, resultTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
            EmitSharedCaptureCopyDecline(copyTemp, keepLabel);
            Emit(new IrInst.RcDrop(resultTemp, "Function", RuntimeManaged: true));
            Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        }

        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(keepLabel));
        int handedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(handedTemp, resultSlot));
        MarkRuntimeManagedTemp(handedTemp, type: resultType);
        return handedTemp;
    }

    // A closure whose environment has no normalizer is copied word for word, dropper included: the
    // copy takes no reference to a capture, yet it and the original each release every one, so a
    // list a stage retained was freed under its owner. Such a closure is handed over itself when its
    // environment holds a reference of its own to each capture; when it borrows one, nothing is
    // handed over and the closure is returned as an unasked one is
    // (GRC_NO_FRESHCLOSUREWITHOUTNORMALIZER).
    private static bool FreshClosureWithoutNormalizerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHCLOSUREWITHOUTNORMALIZER") is null;

    private bool OwnsEveryCaptureOfFreshClosure(string label)
        => _ownsEveryCaptureLabels.Contains(label) && !_borrowsSomeCaptureLabels.Contains(label);

    // The label of the closure when its environment has no normalizer to copy it with; null when it
    // has one or captures nothing.
    private string? FreshClosureWithoutNormalizer(int temp, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is IrInst.MakeClosure closure)
        {
            return closure.EnvSizeBytes > 0 && !_runtimeManagedClosureNormalizerLabels.ContainsKey(closure.FuncLabel)
                ? closure.FuncLabel
                : null;
        }

        return definition is IrInst.LoadLocal { Slot: int slot } && depth <= 4
            ? _inst.OfType<IrInst.StoreLocal>()
                .Where(store => store.Slot == slot)
                .Select(store => FreshClosureWithoutNormalizer(store.Source, depth + 1))
                .FirstOrDefault(label => label is not null)
            : null;
    }

    // A closure made on the reference-counted heap by this function: made here, or stored once
    // into the slot it is loaded from.
    private bool IsFreshRuntimeManagedClosure(int temp, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is IrInst.MakeClosure { RuntimeManaged: true })
        {
            return true;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot } || depth > 4)
        {
            return false;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        return stores.Count == 1 && IsFreshRuntimeManagedClosure(stores[0].Source, depth + 1);
    }
}
