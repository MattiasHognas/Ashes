using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The counted values a task body without an await is handed. Such a body owns nothing: its calls
/// ask for the arena form of what they answer, and the body's value is copied into the arena for the
/// task. A closure, and any value holding one, has no such form and comes back counted. A closure
/// that is the body's value (<c>async(mk(i))</c>) went into the task as it was, and a value a match
/// took apart (<c>async(match pair(i) with | (f, _) -> f(Unit))</c>) had no owner either, so both were
/// left with everything they capture. The task stores the closure's arena copy and the reference
/// the body produced is released (<c>GRC_NO_COMPLETEDTASKCLOSURECOPY</c>). A matched value waits in a
/// slot, cleared where the body starts, and is released behind the copy of the body's value, which
/// holds no part of it (<c>GRC_NO_COMPLETEDTASKMATCHEDOWNER</c>).
/// </summary>
public sealed partial class Lowering
{
    private sealed record CompletedTaskOwners(List<IrInst> Body, List<(int Slot, TypeRef Type)> Slots);

    // The matched values of the completed task's body being lowered; null outside one.
    private CompletedTaskOwners? _completedTaskOwners;

    private CompletedTaskOwners? BeginCompletedTaskOwners()
        => GeneralRcEnabled && RuleSwitches.COMPLETEDTASKMATCHEDOWNER
            ? new CompletedTaskOwners(_inst, [])
            : null;

    private void KeepMatchedOwnerOfCompletedTask(Expr matchValue, int valueTemp, TypeRef valueType)
    {
        if (matchValue is not Expr.Var && IsOwnedValueOfCompletedTask(valueTemp))
        {
            KeepOwnerOfCompletedTask(valueTemp, Prune(valueType));
        }
    }

    private void KeepOwnerOfCompletedTask(int valueTemp, TypeRef type)
        => _ = TryKeepOwnerOfCompletedTask(valueTemp, type);

    private bool TryKeepOwnerOfCompletedTask(int valueTemp, TypeRef type)
    {
        if (_completedTaskOwners is not { } owners
            || !ReferenceEquals(owners.Body, _inst)
            || AllowsAsyncIndependentRcPlacement
            || CanArenaReset(type)
            || ContainsUnresolvedLayoutType(type, [])
            || HasFreeTypeVariables(type)
            || TypeHoldsResource(type, 0))
        {
            return false;
        }

        int slot = NewLocal();
        int clearedTemp = NewTemp();
        InsertBehindRecorded(TaskJoinFlagClearingIndex(), [new IrInst.LoadConstInt(clearedTemp, 0), new IrInst.StoreLocal(slot, clearedTemp)]);
        Emit(new IrInst.StoreLocal(slot, valueTemp));
        owners.Slots.Add((slot, type));
        return true;
    }

    // `async(let js = [text(i)] in match js with | h :: _ -> Error(h) | [] -> st)`: a value a `let`
    // binds only to be taken apart is built counted and owned by the `let`, also in a body that
    // otherwise owns nothing. The arm's cell is an arena cell over the matched part, without a
    // reference of its own, and the end of the `let` released the value under it, ahead of the copy
    // made for the task. Where the `let` answers a value that is not counted, its owner waits with
    // the matched values and is released behind that copy (GRC_NO_COMPLETEDTASKLETOWNER).
    private void KeepLetOwnerOfCompletedTask(Expr.Let let, (int Temp, TypeRef Type) result)
    {
        if (!RuleSwitches.COMPLETEDTASKLETOWNER
            || _completedTaskOwners is not { } owners
            || !ReferenceEquals(owners.Body, _inst)
            || _asyncBodyContract
            || _collectInferredTraitElaboration
            || _ownershipScopes.Count == 0
            || LookupOwnedValue(let.Name) is not
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                PerceusPatternOwner: false,
                PlacedPatternOwnerRelease: null,
                Type: { } type,
            } owner
            || owner.FrameDepth != _lambdaDepth
            || !_ownershipScopes.Peek().Values.Any(scoped => ReferenceEquals(scoped, owner))
            || CanArenaReset(Prune(result.Type))
            || IsRuntimeManagedResultTemp(result.Temp)
            || !ExprReferencesName(let.Body, let.Name, shadowed: false))
        {
            return;
        }

        int ownerTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownerTemp, owner.Slot));
        if (TryKeepOwnerOfCompletedTask(ownerTemp, Prune(type)))
        {
            owner.ReleaseKind = ResourceReleaseKind.Moved;
        }
    }

    // Behind a body value that shares nothing with the matched values. `closureTemp` is the body's
    // closure as it was before its copy: a closure the body built in the arena borrows what it
    // captures, so the matched values stay under it.
    private void ReleaseMatchedOwnersOfCompletedTask(CompletedTaskOwners? owners, int closureTemp = -1)
    {
        if (owners is not { Slots.Count: > 0 })
        {
            return;
        }

        string borrowedLabel = NewLabel("task_matched_owners_borrowed");
        if (closureTemp >= 0)
        {
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, closureTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, borrowedLabel));
        }

        foreach ((int slot, TypeRef type) in owners.Slots)
        {
            int ownerTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownerTemp, slot));
            string doneLabel = NewLabel("task_matched_owner_none");
            EmitSkipUnlessReferenceCounted(ownerTemp, doneLabel);
            EmitRuntimeManagedChildDrop(ownerTemp, type);
            Emit(new IrInst.Label(doneLabel));
        }

        Emit(new IrInst.Label(borrowedLabel));
    }

    // Only a value known to be the body's own. A call may answer a counted value its caller holds
    // (`async(same(st))` with `let same x = x`); one holding a closure is settled at the call by the
    // callee's answer (Lowering.TaskBodyClosureResultCopy.cs), any other came back in its arena form.
    private bool IsOwnedValueOfCompletedTask(int temp)
        => IsNewlyProducedRcTemp(temp);

    private bool IsOwnedClosureArmOfCompletedTask(int temp, TypeRef resultType)
        => _completedTaskOwners is not null && (IsCompletedTaskClosure(resultType) || IsCompletedTaskClosureHolder(resultType)) && IsOwnedValueOfCompletedTask(temp);

    private bool IsCompletedTaskClosureHolder(TypeRef resultType)
        => RuleSwitches.COMPLETEDTASKHOLDERCOPY
            && resultType is not TypeRef.TFun
            && TakesClosureHolderCopyInTaskBody(resultType);

    // A list, tuple or constructor holding closures that is the body's value: a name read out of
    // the enclosing scope (`let ys = mks(i) in async(ys)`), whose owner is released under the task,
    // or a value the arm taken retained for the task, which nothing released. The task stores a copy
    // sharing nothing with it, and the body's own reference and the matched values are released
    // behind the copy. A value with a part no copy covers is stored as it is, with its owners
    // (GRC_NO_COMPLETEDTASKHOLDERCOPY).
    private int CopyCompletedTaskHolderIntoArena(int valueTemp, TypeRef resultType, CompletedTaskOwners? owners)
    {
        int? flagSlot = TaskResultOwnedFlagSlot(valueTemp);
        bool owned = IsOwnedValueOfCompletedTask(valueTemp);
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, valueTemp));
        string keptLabel = NewLabel("task_holder_kept");
        Emit(new IrInst.StoreLocal(resultSlot, EmitIndependentTaskBodyCopy(valueTemp, resultType, keptLabel)));
        ReleaseMatchedOwnersOfCompletedTask(owners);
        if (flagSlot is int slot)
        {
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadLocal(flagTemp, slot));
            Emit(new IrInst.JumpIfFalse(flagTemp, keptLabel));
        }

        if (flagSlot is not null || owned)
        {
            EmitSkipUnlessReferenceCounted(valueTemp, keptLabel);
            EmitRuntimeManagedChildDrop(valueTemp, resultType);
        }

        Emit(new IrInst.Label(keptLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, resultSlot));
        return storedTemp;
    }

    private bool IsCompletedTaskClosure(TypeRef resultType)
        => resultType is TypeRef.TFun
            && ArenaClosureTwinEnabled
            && !ContainsUnresolvedLayoutType(resultType, [])
            && !HasFreeTypeVariables(resultType)
            && RuleSwitches.COMPLETEDTASKCLOSURECOPY;

    // The closure a completed task stores: its arena copy when it is counted, or, for a closure whose
    // label has no copy, the closure with a reference of its own. A closure the body only read (a
    // `let` around the task, a parameter) is copied as well: its owner is released under the task.
    // The matched values go before the body's own reference to the closure, whose header says
    // whether they may.
    private int CopyCompletedTaskClosureIntoArena(int closureTemp, TypeRef resultType, CompletedTaskOwners? owners)
    {
        int? flagSlot = TaskResultOwnedFlagSlot(closureTemp);
        int copyTemp = EmitDemotedClosureArenaCopy(closureTemp, resultType, DemotedClosureIsItsOwnHolder);
        ReleaseMatchedOwnersOfCompletedTask(owners, closureTemp);
        if (flagSlot is null && !IsOwnedValueOfCompletedTask(closureTemp))
        {
            return copyTemp;
        }

        string keptLabel = NewLabel("task_closure_release_done");
        if (flagSlot is int slot)
        {
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadLocal(flagTemp, slot));
            Emit(new IrInst.JumpIfFalse(flagTemp, keptLabel));
        }

        EmitSkipUnlessReferenceCounted(closureTemp, keptLabel);
        Emit(new IrInst.RcDrop(closureTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(keptLabel));
        return copyTemp;
    }
}
