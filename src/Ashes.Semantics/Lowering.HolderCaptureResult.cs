namespace Ashes.Semantics;

/// <summary>
/// The hand-over of a constructor over a closure that captured a handed-over value of a type with
/// a function field (<c>let inner = app(mk) in Action(given (x) -> run(inner)(x))</c>). No rule
/// normalizes such a capture, since an arena value of the type may hold a closure whose own
/// captures are borrowed, so the closure and the constructor stay in the arena, and the
/// owned slot of <c>inner</c> and the owners the closure borrows were left behind. A caller that
/// asks gets a reference-counted copy of the cell and its closure, which takes a reference of its
/// own to each capture, and the owners are released behind it
/// (<c>GRC_NO_HOLDERCAPTURERESULT</c>). Whether the captured value is counted is known only at run
/// time: the environment normalizer tests it, and every capture of unbounded size with it, and
/// shares the captures as they are when one lies in the arena, which declines the hand-over. So
/// nothing of unbounded size is ever copied.
/// </summary>
public sealed partial class Lowering
{
    private static bool HolderCaptureResultEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HOLDERCAPTURERESULT") is null;

    // The heap captures of such a closure: one that has to be counted is retained, any other is
    // normalized.
    private readonly record struct HolderClosureCapture(int EnvOffset, TypeRef Type, bool MustBeCounted);

    private sealed record HolderClosurePlan(List<HolderClosureCapture> HeapCaptures, int CaptureCount);

    private readonly Dictionary<string, HolderClosurePlan> _holderClosurePlans = new(StringComparer.Ordinal);

    // Labels whose normalizer owns the captures only when it finds them counted: no rule that relies
    // on a copy owning its environment may count on them.
    private readonly HashSet<string> _runTimeDecidedNormalizerLabels = new(StringComparer.Ordinal);

    private void NoteHolderClosurePlan(string closureLabel, IReadOnlyList<string> captures, List<Binding> bindings, bool capturesSelfOrEvidence)
    {
        if (!HolderCaptureResultEnabled || capturesSelfOrEvidence || bindings.Exists(binding => binding is Binding.Self))
        {
            return;
        }

        List<HolderClosureCapture> heapCaptures = [];
        bool capturesHolder = false;
        for (int index = 0; index < bindings.Count; index++)
        {
            TypeRef type = Prune(bindings[index].Type);
            if (CanArenaReset(type) || IsSharedTopLevelFunctionCapture(captures[index], bindings[index], type))
            {
                continue;
            }

            bool holder = IsHandedOverHolderCapture(captures[index], type);
            capturesHolder |= holder;
            if (HolderCaptureMustBeCounted(captures[index], bindings[index], type, holder) is not { } mustBeCounted)
            {
                return;
            }

            heapCaptures.Add(new HolderClosureCapture(index * 8, type, mustBeCounted));
        }

        if (capturesHolder)
        {
            _holderClosurePlans[closureLabel] = new HolderClosurePlan(heapCaptures, bindings.Count);
        }
    }

    // A capture bound to a call result an owned slot may hold, of a type with a function field.
    private bool IsHandedOverHolderCapture(string name, TypeRef type)
        => RequestsClosureHolderResult(type)
            && _handedOverClosureResultsByBody.TryGetValue(_inst, out HandedOverClosureResultSet? results)
            && results.Names.Contains(name);

    // Null for a capture no copy can own.
    private bool? HolderCaptureMustBeCounted(string name, Binding binding, TypeRef type, bool holder)
    {
        if (holder || IsHandedOverClosureCapture(name, type))
        {
            return true;
        }

        if (type is TypeRef.TFun)
        {
            return IsStaticFunctionCapture(name, binding, type) || IsResultCopyOnlyCapture(name, binding, type) ? false : null;
        }

        if (MayHoldHiddenReference(type, new HashSet<string>(StringComparer.Ordinal)))
        {
            return null;
        }

        if (IsBoundedHeapType(type, new HashSet<string>(StringComparer.Ordinal)))
        {
            return false;
        }

        return CanRuntimeNormalizeClosureCapture(type) || IsGeneralRcValueType(type) || IsWrappedOwnFieldType(type) ? true : null;
    }

    private void SynthesizeHolderClosureNormalizer(string closureLabel, HolderClosurePlan plan)
    {
        if (!_runTimeDecidedNormalizerLabels.Add(closureLabel))
        {
            return;
        }

        List<(int EnvOffset, TypeRef Type)> owned = [.. plan.HeapCaptures.Select(capture => (capture.EnvOffset, capture.Type))];
        string dropperLabel = SynthesizeRuntimeManagedClosureDropper(owned);
        string label = closureLabel + "$env_normalize";
        _runtimeManagedClosureNormalizerLabels[closureLabel] = label;
        SynthesizedBodyState saved = BeginSynthesizedBody();
        int sourceEnvSlot = NewLocal();
        int targetEnvSlot = NewLocal();
        int sourceEnvTemp = NewTemp();
        int targetEnvTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceEnvTemp, sourceEnvSlot));
        Emit(new IrInst.LoadLocal(targetEnvTemp, targetEnvSlot));
        int[] captureTemps = new int[plan.CaptureCount];
        for (int index = 0; index < captureTemps.Length; index++)
        {
            captureTemps[index] = NewTemp();
            Emit(new IrInst.LoadMemOffset(captureTemps[index], sourceEnvTemp, index * 8));
            Emit(new IrInst.StoreMemOffset(targetEnvTemp, index * 8, captureTemps[index]));
        }

        string sharedLabel = NewLabel("holder_closure_captures_shared");
        foreach (HolderClosureCapture capture in plan.HeapCaptures.Where(capture => capture.MustBeCounted))
        {
            EmitSkipIfArenaValue(captureTemps[capture.EnvOffset / 8], sharedLabel);
        }

        foreach (HolderClosureCapture capture in plan.HeapCaptures)
        {
            int captureTemp = captureTemps[capture.EnvOffset / 8];
            int ownedTemp = capture.MustBeCounted ? EmitRuntimeManagedNullableDup(captureTemp) : EmitRuntimeManagedTcoDeepCopy(captureTemp, capture.Type);
            Emit(new IrInst.StoreMemOffset(targetEnvTemp, capture.EnvOffset, ownedTemp));
        }

        int dropperTemp = NewTemp();
        Emit(new IrInst.LoadFuncAddr(dropperTemp, dropperLabel));
        Emit(new IrInst.Return(dropperTemp));
        Emit(new IrInst.Label(sharedLabel));
        int noDropperTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(noDropperTemp, 0));
        Emit(new IrInst.Return(noDropperTemp));
        AddFunction(
            new IrFunction(label, new List<IrInst>(_inst), _nextLocalSlot, _nextTempSlot, true),
            CreateClosureNormalizerOrigin(label, closureLabel, owned));
        RestoreEnclosingBodyState(saved);
    }

    // The function's result as cells it built in the arena itself: the constructors whose closure
    // field is, wherever the result is such a cell, a closure with a plan. Empty when some cell the
    // result may be was built elsewhere, or holds another closure.
    private List<ConstructorSymbol> HolderCaptureResultConstructors(int resultTemp, TypeRef resultType, out HashSet<string> closureLabels)
    {
        closureLabels = new HashSet<string>(StringComparer.Ordinal);
        List<IrInst.AllocAdt> cells = [];
        if (!HolderCaptureResultEnabled
            || _holderClosurePlans.Count == 0
            || !RequestsClosureHolderResult(resultType)
            || Prune(resultType) is not TypeRef.TNamedType named
            || !CollectBuiltResultCells(resultTemp, cells, 0))
        {
            return [];
        }

        List<ConstructorSymbol> constructors = [];
        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            int tag = GetConstructorTag(constructor);
            if (ClosureFieldOfHolder(constructor, named) is not { } closureField
                || !cells.Exists(cell => cell.Tag == tag))
            {
                continue;
            }

            foreach (IrInst.AllocAdt cell in cells.Where(cell => cell.Tag == tag))
            {
                if (cell.RuntimeManaged
                    || StoredFieldOf(cell, closureField) is not { } closureTemp
                    || ReturnedClosureLiteralLabel(closureTemp) is not { } label
                    || !_holderClosurePlans.ContainsKey(label)
                    || AppliedResultMayBorrowEnvironment(label))
                {
                    return [];
                }

                closureLabels.Add(label);
            }

            constructors.Add(constructor);
        }

        // Beside such a cell, one of strings and scalars alone reaches none of the owners once it is
        // copied, and is handed over the same way.
        return constructors.Count == 0
            ? constructors
            : [.. constructors, .. named.Symbol.Constructors.Where(constructor =>
                HoldsStringsAlone(constructor, named) && cells.Exists(cell => cell.Tag == GetConstructorTag(constructor)))];
    }

    private bool HoldsStringsAlone(ConstructorSymbol constructor, TypeRef.TNamedType named)
        => constructor.Arity > 0
            && Enumerable.Range(0, constructor.Arity).All(index =>
                Prune(InstantiateConstructorParameterType(constructor, index, named)) is var fieldType
                && (fieldType is TypeRef.TStr || CanArenaReset(fieldType)));

    private int? StoredFieldOf(IrInst.AllocAdt cell, int fieldIndex)
    {
        List<IrInst.SetAdtField> stores = [.. _inst.OfType<IrInst.SetAdtField>().Where(store => store.Ptr == cell.Target && store.FieldIndex == fieldIndex)];
        return stores.Count == 1 ? stores[0].Source : null;
    }

    private bool CollectBuiltResultCells(int temp, List<IrInst.AllocAdt> cells, int depth)
    {
        switch (DefinitionOf(temp))
        {
            case IrInst.AllocAdt cell:
                cells.Add(cell);
                return true;
            case IrInst.LoadConstInt { Value: 0 }:
                return true;
            case IrInst.LoadLocal load when depth <= 16:
                List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot)];
                return stores.Count > 0 && stores.TrueForAll(store => CollectBuiltResultCells(store.Source, cells, depth + 1));
            default:
                return false;
        }
    }

    // The one function field of a constructor whose other fields are scalars and strings.
    private int? ClosureFieldOfHolder(ConstructorSymbol constructor, TypeRef.TNamedType named)
    {
        int? closureField = null;
        for (int index = 0; index < constructor.Arity; index++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
            if (fieldType is TypeRef.TFun && closureField is null)
            {
                closureField = index;
            }
            else if (fieldType is not TypeRef.TStr && !CanArenaReset(fieldType))
            {
                return null;
            }
        }

        return closureField;
    }

    // The result's copy at the return, the owners it was read from released behind it. Two copies can
    // do so, and the kept let owners have one reference to give up: the counted one handed to a
    // caller that asked is tried first and, made, jumps over the arena copy that shares nothing with
    // the result (CopyOwnedClosurePartOfReturnedTuple), which takes the owners on every other path.
    private int CopyResultAheadOfItsOwners(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        List<ConstructorSymbol> constructors = HolderCaptureResultConstructors(resultTemp, resultType, out HashSet<string> closureLabels);
        if (inLoop || constructors.Count == 0 || Prune(resultType) is not TypeRef.TNamedType named)
        {
            return CopyOwnedClosurePartOfReturnedTuple(resultTemp, resultType, kept, inLoop);
        }

        foreach (string label in closureLabels)
        {
            SynthesizeHolderClosureNormalizer(label, _holderClosurePlans[label]);
        }

        int resultSlot = NewLocal();
        string keepLabel = NewLabel("holder_capture_result_kept");
        string doneLabel = NewLabel("holder_capture_result_done");
        EmitJumpUnlessTuplePartsRequested(keepLabel);
        EmitSkipUnlessPresent(resultTemp, keepLabel);
        EmitJumpIfReferenceCounted(resultTemp, keepLabel);
        EmitHolderCaptureResultHandOver(resultTemp, resultSlot, named, constructors, kept, keepLabel, doneLabel);
        Emit(new IrInst.Label(keepLabel));
        Emit(new IrInst.StoreLocal(resultSlot, CopyOwnedClosurePartOfReturnedTuple(resultTemp, resultType, kept, inLoop)));
        Emit(new IrInst.Label(doneLabel));
        int returnedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(returnedTemp, resultSlot));
        return returnedTemp;
    }

    // The slots released here are zeroed, so whatever the return releases after it skips them.
    private void EmitHolderCaptureResultHandOver(
        int resultTemp,
        int resultSlot,
        TypeRef.TNamedType named,
        List<ConstructorSymbol> constructors,
        List<GeneralRcOwnedSlot> kept,
        string keepLabel,
        string doneLabel)
    {
        List<KeptOwnerAwaitingResultCopy> owners = _ownersBehindIndependentCopy is { } noted && ReferenceEquals(noted.Body, _inst) ? noted.Owners : [];
        foreach (ConstructorSymbol constructor in constructors)
        {
            string otherLabel = NewLabel("holder_capture_result_other_constructor");
            if (!IsTaglessConstructor(constructor))
            {
                int tagTemp = NewTemp();
                Emit(new IrInst.GetAdtTag(tagTemp, resultTemp));
                int expectedTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(expectedTemp, GetConstructorTag(constructor)));
                int sameTagTemp = NewTemp();
                Emit(new IrInst.CmpIntEq(sameTagTemp, tagTemp, expectedTemp));
                Emit(new IrInst.JumpIfFalse(sameTagTemp, otherLabel));
            }

            EmitHolderCaptureResultCopy(resultTemp, resultSlot, named, constructor, keepLabel);
            EmitResultHandOverMask(WholeResultHandedOverBit);
            EmitGeneralRcOwnedSlotDrops([.. kept.Where(IsReleasedBehindHolderCopy)]);
            EmitKeptOwnerDrops(owners);
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(otherLabel));
        }
    }

    private void EmitHolderCaptureResultCopy(int resultTemp, int resultSlot, TypeRef.TNamedType named, ConstructorSymbol constructor, string keepLabel)
    {
        bool tagless = IsTaglessConstructor(constructor);
        int closureField = ClosureFieldOfHolder(constructor, named) ?? -1;
        int closureCopyTemp = -1;
        if (closureField >= 0)
        {
            int closureTemp = NewTemp();
            Emit(new IrInst.GetAdtField(closureTemp, resultTemp, closureField, tagless));
            closureCopyTemp = NewTemp();
            Emit(new IrInst.CopyOutClosure(closureCopyTemp, closureTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
            EmitSharedCaptureCopyDecline(closureCopyTemp, keepLabel);
        }

        int copyTemp = NewTemp();
        Emit(new IrInst.AllocAdt(copyTemp, GetConstructorTag(constructor), constructor.Arity, RuntimeManaged: true, Tagless: tagless));
        for (int index = 0; index < constructor.Arity; index++)
        {
            int storedTemp = closureCopyTemp;
            if (index != closureField)
            {
                storedTemp = NewTemp();
                Emit(new IrInst.GetAdtField(storedTemp, resultTemp, index, tagless));
                if (Prune(InstantiateConstructorParameterType(constructor, index, named)) is TypeRef.TStr)
                {
                    storedTemp = EmitOwnedStringFieldCopy(storedTemp);
                }
            }

            Emit(new IrInst.SetAdtField(copyTemp, index, storedTemp, tagless));
        }

        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
    }

    // The slots KeepHandedOverClosureResult filled in the function being lowered: a call result
    // held for the function, which no reuse token can have taken for the result.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _keptCallResultSlots = new(ReferenceEqualityComparer.Instance);

    private void NoteKeptCallResultSlot(GeneralRcOwnedSlot owned)
    {
        if (!_keptCallResultSlots.TryGetValue(_inst, out HashSet<int>? slots))
        {
            slots = [];
            _keptCallResultSlots[_inst] = slots;
        }

        slots.Add(owned.Slot);
    }

    private bool IsKeptCallResultSlot(GeneralRcOwnedSlot owned)
        => owned is { Predecessor: false, Loop: null } && _keptCallResultSlots.TryGetValue(_inst, out HashSet<int>? slots) && slots.Contains(owned.Slot);

    // The runtime filter of a kept call result lets a cell with a function field through as well:
    // the type is resolved and released through the live constructor's fields, and such a cell is
    // handed over only when it is counted with every capture its own.
    private List<WrappedResultConstructor> KeptCallResultConstructors(TypeRef resultType)
    {
        List<WrappedResultConstructor> kept = WrappedOwnFieldKeptConstructors(resultType);
        if (kept.Count == 0
            || !HolderCaptureResultEnabled
            || !RequestsClosureHolderResult(resultType)
            || Prune(resultType) is not TypeRef.TNamedType named)
        {
            return kept;
        }

        return [.. kept, .. named.Symbol.Constructors
            .Where(constructor => (ClosureFieldOfHolder(constructor, named) is not null || HoldsStringsAlone(constructor, named))
                && !kept.Exists(wrapper => wrapper.Tag == GetConstructorTag(constructor)))
            .Select(constructor => new WrappedResultConstructor(GetConstructorTag(constructor), constructor.Arity, IsTaglessConstructor(constructor), -1, []))];
    }
}
