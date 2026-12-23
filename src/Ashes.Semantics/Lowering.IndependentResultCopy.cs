using Ashes.Frontend;

namespace Ashes.Semantics;

// A let owner an arena closure borrows is kept past its let when the let's value can hold that
// closure (KeepOwnerBorrowedByEscapingArenaClosure), and was never released when the function's
// result was no admitted copy: a closure over a constrained function (`let g = given (y) -> f(y)
// in g`), whose type has no counted copy, or an aggregate holding one. The function returns a copy
// of its result in the arena that shares nothing with it instead: every string copied, every
// closure, counted or not, replaced by a closure running the twin of its label over a copy of its
// environment, and each closure captured there copied the same way. Nothing the function built is
// read through that copy, so the kept owners are released behind it with the owned closures. A
// closure with no such copy returns the result as it was, and the owners stay
// (GRC_NO_INDEPENDENTRESULTCOPY).
public sealed partial class Lowering
{
    private static bool IndependentResultCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INDEPENDENTRESULTCOPY") is null;

    private const int MaxIndependentCopyLabels = 64;

    // How many closures deep a copy goes: a chain of closures each capturing the one before
    // (`let recursive chain (n: Int) = .. let prev = chain(n - 1) in given (x) -> prev(x) + k`) would
    // otherwise be copied whole by every call that adds one.
    private const int IndependentCopyDepth = 8;

    // The owners the function being finished kept, for the copy its return may make.
    private (List<IrInst> Body, List<KeptOwnerAwaitingResultCopy> Owners)? _ownersBehindIndependentCopy;

    private List<KeptOwnerAwaitingResultCopy> TakeOwnersBehindIndependentCopy(bool inLoop)
    {
        (List<IrInst> Body, List<KeptOwnerAwaitingResultCopy> Owners)? noted = _ownersBehindIndependentCopy;
        _ownersBehindIndependentCopy = null;
        return IndependentResultCopyEnabled && !inLoop && noted is { } mine && ReferenceEquals(mine.Body, _inst) ? mine.Owners : [];
    }

    // The dispatchers and environment copiers sharing nothing with the closure they copy.
    private readonly HashSet<string> _independentClosureCopyDispatchers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _independentEnvironmentCopierLabels = new(StringComparer.Ordinal);
    private bool _independentCopierActive;

    // While set, a returned aggregate's closures are copied through those dispatchers.
    private bool _independentReturnedCopy;

    private string IndependentClosureCopyDispatcherLabel(TypeRef type)
    {
        TypeRef resolved = ResolveTypeDeep(type);
        string key = "independent " + Pretty(resolved);
        if (_arenaClosureCopyDispatchers.TryGetValue(key, out (string Label, TypeRef Type) existing))
        {
            return existing.Label;
        }

        if (HasFreeTypeVariables(resolved))
        {
            _evidenceCaptureDispatcherTypes.Add(Pretty(resolved));
        }

        string label = $"__arena_closure_copy_{_arenaClosureCopyDispatchers.Count}";
        _arenaClosureCopyDispatchers[key] = (label, resolved);
        _arenaAcceptingClosureCopyDispatchers.Add(label);
        _independentClosureCopyDispatchers.Add(label);
        return label;
    }

    // A slot owning one reference to a value of a known type holding no closure (the duplicate of an
    // owner a call was handed inside a tuple): the result reaches it no more once it is copied.
    private bool IsPlainOwnedValueSlot(GeneralRcOwnedSlot owned)
        => owned is { Predecessor: false, Loop: null, HandedOwnersOf: < 0, KeptOf: < 0, HandedOverParts: false }
            && IsKeptOwnerReleasableType(owned.Type);

    // What a dispatcher tests for zero to find a closure that captures nothing: an independent one
    // meets arena closures over an allocated environment of no bytes, so it reads the size.
    private int EmptyEnvironmentTestTemp(string dispatcherLabel, int closureTemp, int environmentTemp)
    {
        if (!_independentClosureCopyDispatchers.Contains(dispatcherLabel))
        {
            return environmentTemp;
        }

        int wordTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(wordTemp, closureTemp, 16));
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, ClosureEnvironmentSizeMask));
        int sizeTemp = NewTemp();
        Emit(new IrInst.AndInt(sizeTemp, wordTemp, maskTemp));
        return sizeTemp;
    }

    // Every closure label of the type with captures, arena closures' included.
    private List<(string ClosureLabel, string Copier)> IndependentClosureCopyCandidates(TypeRef type)
    {
        List<string> labels = [.. _arenaClosureTwinSources.Keys
            .Where(label => _closureLabelTypes.TryGetValue(label, out TypeRef? labelType)
                && (TypesStructurallyEqual(ResolveTypeDeep(labelType), type)
                    || EvidenceBodyLabelAnswersType(label, labelType, type)
                    || EvidenceCaptureTypeAnswersLabel(type, labelType)
                    || DictionaryEntryLabelAnswersType(label, labelType, type)))
            .Order(StringComparer.Ordinal)];
        if (labels.Count > MaxIndependentCopyLabels)
        {
            return [];
        }

        List<(string ClosureLabel, string Copier)> candidates = [];
        foreach (string label in labels)
        {
            if (IndependentEnvironmentCopierLabel(label) is { } copier)
            {
                candidates.Add((label, copier));
            }
        }

        return candidates;
    }

    private string? IndependentEnvironmentCopierLabel(string closureLabel)
    {
        if (_independentEnvironmentCopierLabels.TryGetValue(closureLabel, out string? existing))
        {
            return existing;
        }

        // A capture of unbounded size (a list, a recursive type) is not copied: a function called once
        // per element of a list its results all capture would copy that list on every call. One held
        // by nothing else is (Lowering.UniqueCaptureIndependentCopy.cs).
        List<TypeRef>? plan = ArenaEnvironmentCopyPlan(closureLabel);
        string? twin = plan is null || !plan.TrueForAll(HasIndependentCaptureCopy) ? null : ArenaClosureTwinLabel(closureLabel);
        string? label = twin is null ? null : closureLabel + "$independent_copy";
        _independentEnvironmentCopierLabels.Add(closureLabel, label);
        if (label is not null)
        {
            bool saved = _independentCopierActive;
            _independentCopierActive = true;
            try
            {
                SynthesizeArenaEnvironmentCopier(label, twin!, plan!);
            }
            finally
            {
                _independentCopierActive = saved;
            }
        }

        return label;
    }

    // A constrained value of no function type (`let p = (pairUp, 1)`) is captured as the closure
    // taking its dictionaries, so that is the type its copy is made at.
    private TypeRef ConstrainedValueCaptureType(Binding binding, TypeRef type)
    {
        if (!IndependentResultCopyEnabled
            || Prune(type) is TypeRef.TFun
            || binding is not (Binding.Scheme or Binding.EnvScheme)
            || !TryGetTraitDictionaryInfo("", binding, out TraitDictionaryFunctionInfo? info))
        {
            return type;
        }

        TypeRef captured = type;
        for (int index = 0; index < info!.Dictionaries.Count; index++)
        {
            captured = new TypeRef.TFun(NewTypeVar(), captured);
        }

        _evidenceCaptureDispatcherTypes.Add(Pretty(ResolveTypeDeep(captured)));
        return captured;
    }

    // A captured closure of an independent copy's environment: copied whether it is counted or not.
    private int EmitIndependentCaptureCopy(int fieldTemp, TypeRef type, int zeroTemp, string noCopyLabel)
    {
        int depthTemp = NewTemp();
        Emit(new IrInst.LoadLocal(depthTemp, 0));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int remainingTemp = NewTemp();
        Emit(new IrInst.SubInt(remainingTemp, depthTemp, oneTemp));
        Emit(new IrInst.JumpIfFalse(remainingTemp, noCopyLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, IndependentClosureCopyDispatcherLabel(type), remainingTemp, fieldTemp));
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, noCopyLabel));
        return copyTemp;
    }

    // The plain owned values a copy releases. One stored beside a closure (`Held(tag)(same(p))`: the
    // field's own reference to tag) is reason enough for the copy by itself: the aggregate is an
    // arena cell that releases nothing (GRC_NO_INDEPENDENTRESULTCOPYVALUES).
    private List<GeneralRcOwnedSlot> ValuesBehindIndependentCopy(List<GeneralRcOwnedSlot> kept, int ownerCount)
        => IndependentResultCopyEnabled
            && (ownerCount > 0 || Environment.GetEnvironmentVariable("GRC_NO_INDEPENDENTRESULTCOPYVALUES") is null)
                ? [.. kept.Where(IsPlainOwnedValueSlot)]
                : [];

    // Nothing is copied on a path none of the slots holds a counted value on.
    private void EmitSkipUnlessAnyKeptValue(List<int> slots, string keptLabel)
    {
        string ownedLabel = NewLabel("independent_result_copy");
        foreach (int slot in slots)
        {
            string nextLabel = NewLabel("independent_result_copy_no_owner");
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, slot));
            EmitSkipUnlessReferenceCounted(valueTemp, nextLabel);
            Emit(new IrInst.Jump(ownedLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Jump(keptLabel));
        Emit(new IrInst.Label(ownedLabel));
    }

    // The result's independent copy in place of the result, the owners and the owned closures
    // released behind it; jumps to the label with nothing released when it has none.
    private void EmitIndependentResultCopy(int resultTemp, TypeRef result, int resultSlot, List<GeneralRcOwnedSlot> slots, List<KeptOwnerAwaitingResultCopy> owners, string keptLabel)
    {
        if (result is TypeRef.TFun)
        {
            EmitJumpIfReferenceCounted(resultTemp, keptLabel);
        }

        bool saved = _independentReturnedCopy;
        _independentReturnedCopy = true;
        int copyTemp = EmitReturnedAggregateCopy(resultTemp, result, ReturnedListLimit(slots.Count + owners.Count), keptLabel);
        _independentReturnedCopy = saved;
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        EmitGeneralRcOwnedSlotDrops(slots);
        EmitKeptOwnerDrops(owners);
    }
}
