namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A function returning a closure literal of its own body (`let xs = f(n) in given (e) -> g(xs)`)
    // that reads an owned value of the function left the value unreleased, and a let settlement of a
    // taken-over record the closure reads declined: the arena closure borrows them. When the label's
    // normalizer copies every capture into a value the copy owns, the closure is copied onto the
    // reference-counted heap instead, the owned values and the record's references are released
    // behind the copy, and the caller owns the copy (`GRC_NO_RETURNEDCLOSURELITERALCOPY`).
    private static bool ReturnedClosureLiteralCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCLOSURELITERALCOPY") is null;

    // Captures only such a copy normalizes: a captured top-level function whose closure has an empty
    // environment (`GRC_NO_EMPTYENVFUNCTIONCAPTURE`), and a captured list of the general contract's
    // types, copied as a call result of the type is normalized (`GRC_NO_CONTRACTLISTCAPTURE`). A label
    // with such a capture gets its normalizer only when this copy asks for it, so no other copy rule
    // and no closure data admission sees it.
    private static bool EmptyEnvironmentFunctionCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EMPTYENVFUNCTIONCAPTURE") is null;

    private static bool ContractListCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONTRACTLISTCAPTURE") is null;

    private sealed record ResultCopyNormalizerPlan(
        List<(int EnvOffset, TypeRef Type)> Captures,
        List<int> SharedOffsets,
        List<TypeRef> CapturedFunctionTypes,
        bool CoversEveryCapture);

    private readonly Dictionary<string, ResultCopyNormalizerPlan> _resultCopyNormalizerPlans = new(StringComparer.Ordinal);

    // Set while the function's result is such a copy: its captures are references of its own.
    private bool _resultCopyOwnsClosureCaptures;

    private bool IsResultCopyOnlyCapture(string name, Binding binding, TypeRef type)
    {
        if (!ReturnedClosureLiteralCopyEnabled)
        {
            return false;
        }

        if (type is TypeRef.TList && ContractListCaptureEnabled && IsGeneralRcValueType(type))
        {
            return true;
        }

        return EmptyEnvironmentFunctionCaptureEnabled
            && type is TypeRef.TFun
            && binding is not Binding.Self
            && TryResolveKnownFunctionLabel(name, out string label)
            && _closureLayoutsByLabel.TryGetValue(label, out var layout)
            && layout.Captures.Count == 0
            && layout.Records == 0;
    }

    private void NoteResultCopyNormalizerPlan(
        string closureLabel,
        List<(int EnvOffset, TypeRef Type)> captures,
        List<int> sharedOffsets,
        List<TypeRef> capturedFunctionTypes,
        bool coversEveryCapture)
    {
        _resultCopyNormalizerPlans[closureLabel] = new ResultCopyNormalizerPlan(captures, sharedOffsets, capturedFunctionTypes, coversEveryCapture);
    }

    // Whether a copy of the label's closure owns every capture: its normalizer covers them, or its
    // plan does, the plan's normalizer being synthesized here.
    private bool CopyOwnsEveryCapture(string label)
    {
        if (HasSoundClosureNormalizer(label))
        {
            return IsEnvironmentOwnedWhenCopiedLabel(label);
        }

        if (!_resultCopyNormalizerPlans.TryGetValue(label, out ResultCopyNormalizerPlan? plan)
            || !plan.CoversEveryCapture
            || !plan.CapturedFunctionTypes.All(IsClosureTypeAdmitted))
        {
            return false;
        }

        _ = SynthesizeRuntimeManagedClosureNormalizer(label, plan.Captures, plan.SharedOffsets);
        return true;
    }

    private int OwnReturnedClosureLiteral(int bodyTemp, TypeRef resultType)
    {
        if (!GeneralRcEnabled
            || !ReturnedClosureLiteralCopyEnabled
            || resultType is not TypeRef.TFun
            || IsRuntimeManagedResultTemp(bodyTemp)
            || !ResultMayBorrowFunctionValues(bodyTemp, resultType)
            || ReturnedClosureLiteralLabel(bodyTemp) is not { } label
            || !CopyOwnsEveryCapture(label))
        {
            return -1;
        }

        _resultCopyOwnsClosureCaptures = true;
        return EmitStageClosureResultCopy(bodyTemp, resultType, answersCaller: true);
    }

    // An owned slot of the function the result can reach, or a let settlement of this body awaiting a
    // result copy.
    private bool ResultMayBorrowFunctionValues(int bodyTemp, TypeRef resultType)
        => _generalRcOwnedSlots.Count > 0
                && OwnedSlotsOutOfResultReach(bodyTemp, resultType, _generalRcOwnedSlots).Count < _generalRcOwnedSlots.Count
            || _letSettlesAwaitingResultCopy.Exists(entry => ReferenceEquals(entry.Body, _inst));

    // The label of the arena closure the temp holds: made here, or stored once into the slot it is
    // loaded from.
    private string? ReturnedClosureLiteralLabel(int temp, int depth = 0)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is IrInst.MakeClosure { RuntimeManaged: false } make)
        {
            return make.FuncLabel;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot } || depth > 4)
        {
            return null;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        return stores.Count == 1 ? ReturnedClosureLiteralLabel(stores[0].Source, depth + 1) : null;
    }
}
