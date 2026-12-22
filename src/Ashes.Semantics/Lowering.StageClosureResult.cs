using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // Calls of a known function whose result is a curry stage's closure with an environment
    // normalizer, by the instruction that defines the call's result.
    private readonly HashSet<IrInst> _normalizableStageClosureResults = new(ReferenceEqualityComparer.Instance);

    private static bool StageClosureResultOwnsRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECLOSURERESULTOWNS") is null;

    private void FinishCallStageClosures(Expr rootExpr, List<int> stageTemps, int argumentCount, (int Temp, TypeRef Type) result)
    {
        ReleaseIntermediateStageClosures(rootExpr, stageTemps, result.Type);
        NoteNormalizableStageClosureResult(rootExpr, argumentCount, result.Temp, result.Type);
    }

    // Records a call whose result is the closure a known curry stage builds, when that closure's
    // environment has a normalizer: an RC copy of it then holds references of its own.
    private void NoteNormalizableStageClosureResult(Expr rootExpr, int argumentCount, int resultTemp, TypeRef resultType)
    {
        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || Prune(resultType) is not TypeRef.TFun
            || argumentCount == 0
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return;
        }

        for (int i = 0; i < argumentCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? next))
            {
                return;
            }

            label = next;
        }

        if (DefinitionOf(resultTemp) is not { } definition)
        {
            return;
        }

        if (HasSoundClosureNormalizer(label))
        {
            _normalizableStageClosureResults.Add(definition);
        }
        else
        {
            NoteStageClosureResultAwaitingAdmission(definition, label);
        }
    }

    // A result that reaches owned values of the function, copied so it holds references of its
    // own: a tuple the owned parts move into, or a curry stage's closure. -1 for any other result.
    private int OwnedCopyOfReachingResult(int bodyTemp, TypeRef resultType)
    {
        if (MovesOwnedPartsIntoTupleResult(bodyTemp, resultType))
        {
            int copyTemp = EmitRuntimeManagedTcoDeepCopy(bodyTemp, resultType);
            MarkRuntimeManagedTemp(copyTemp);
            return copyTemp;
        }

        int stageCopyTemp = OwnStageClosureResult(bodyTemp, resultType);
        if (stageCopyTemp >= 0)
        {
            return stageCopyTemp;
        }

        int literalCopyTemp = OwnReturnedClosureLiteral(bodyTemp, resultType);
        return literalCopyTemp >= 0 ? literalCopyTemp : OwnAdmittedClosureResult(bodyTemp, resultType);
    }

    // The same closure as the result of a `let` whose reference-counted owner it reads
    // (`let xs = makeList(n) in sumList(xs)`): the owner's release at the end of the scope freed
    // the list the closure still borrowed. The copy takes its own reference first.
    private (int Temp, TypeRef Type) OwnStageClosureLetResult(string name, (int Temp, TypeRef Type) result)
    {
        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || Prune(result.Type) is not TypeRef.TFun
            || LookupOwnedValue(name) is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, ReleaseKind: ResourceReleaseKind.None }
            || IsRuntimeManagedResultTemp(result.Temp)
            || !(IsNormalizableStageClosureValue(result.Temp, result.Type) || IsCopyableArenaClosureOfLocalCall(result.Temp)))
        {
            return result;
        }

        return (EmitStageClosureResultCopy(result.Temp, Prune(result.Type)), result.Type);
    }

    // A function returning a curry stage's arena closure that reads an owned value of the function
    // (`sumList(makeList(n))`) left the value unreleased, since the closure borrows it. The closure
    // is copied onto the reference-counted heap instead: its normalizer gives the copy references of
    // its own, released by its dropper, so the owned values are released behind it and the caller
    // owns the closure. A closure that already is reference-counted is returned as it is.
    private int OwnStageClosureResult(int bodyTemp, TypeRef resultType)
    {
        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || resultType is not TypeRef.TFun
            || _generalRcOwnedSlots.Count == 0
            || IsRuntimeManagedResultTemp(bodyTemp)
            || !IsNormalizableStageClosureValue(bodyTemp, resultType)
            || OwnedSlotsOutOfResultReach(bodyTemp, resultType, _generalRcOwnedSlots).Count == _generalRcOwnedSlots.Count)
        {
            return -1;
        }

        return EmitStageClosureResultCopy(bodyTemp, resultType);
    }

    // A closure built by a call recorded above, directly or, when its type is admitted to
    // reference-counted data, through the slot a `match` or `if` joins its arms in, every arm storing
    // such a closure (or the zero of an arm that cannot complete). A joined closure copied onto the
    // reference-counted heap is released by the data holding it only when that data is itself
    // reference-counted, which is what the admission decides.
    private bool IsNormalizableStageClosureValue(int temp, TypeRef? joinType, int depth = 0)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is null || depth > 4)
        {
            return false;
        }

        if (_normalizableStageClosureResults.Contains(definition))
        {
            return true;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot })
        {
            return false;
        }

        bool stored = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.StoreLocal store || store.Slot != slot)
            {
                continue;
            }

            stored = true;
            if (DefinitionOf(store.Source) is IrInst.LoadConstInt { Value: 0 })
            {
                continue;
            }

            if (!IsNormalizableStageClosureValue(store.Source, joinType, depth + 1))
            {
                return false;
            }
        }

        return stored && StageClosureJoinAdmitted(joinType);
    }

    private int EmitStageClosureResultCopy(int bodyTemp, TypeRef resultType)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        int countedTemp = NewTemp();
        string copyLabel = NewLabel("rc_stage_closure_result_copy");
        string doneLabel = NewLabel("rc_stage_closure_result_done");
        int zeroTemp = NewTemp();
        int presentTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.CmpIntNe(presentTemp, bodyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        Emit(new IrInst.IsReferenceCounted(countedTemp, bodyTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        RetainBorrowedClosureStageResult(bodyTemp);
        MoveParkedClosureSlotsHeldByResult(bodyTemp);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, bodyTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp, type: resultType);
        return resultTemp;
    }

    private bool StageClosureJoinAdmitted(TypeRef? type)
        => StageClosureJoinEnabled && type is not null && IsClosureDataAdmissible(type);

    private static bool StageClosureJoinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECLOSUREJOIN") is null;
}
