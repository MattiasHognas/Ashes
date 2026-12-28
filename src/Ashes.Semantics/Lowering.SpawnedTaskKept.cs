using Ashes.Frontend;

namespace Ashes.Semantics;

// A task a name keeps past its `spawn` (`let t = async(.. names ..) in let _a = spawn(t) in let _b =
// spawn(t) in ..`, or a later `await t` or `fork(t)`). `spawn` starts a copy of the frame, and the
// references the frame was given for its captures when the task was made went with the first copy: the
// second one, or the task itself, released them again.
//
// The copy of such a task takes references of its own, and the task keeps those it was given. They are
// released by its teardown when the task itself runs, and at the end of the name's scope, or at the
// back edge leaving it, when it was only ever copied. Its frame dropper knows the captures and answers
// both requests. A task that was started is not copied: the words of its frame belong to the run
// (GRC_NO_SPAWNEDTASKKEPT).
public sealed partial class Lowering
{
    /// <summary>Asks a frame dropper to take one more reference to each capture the frame was given.</summary>
    internal const long ShareCapturesRequest = 2;

    /// <summary>Asks a frame dropper to release the references of a task that is never started.</summary>
    internal const long ReturnCapturesRequest = 3;

    private static bool SpawnedTaskKeptEnabled
        => RuleSwitches.SPAWNEDTASKKEPT;

    // The binding slots of the tasks named past their spawn.
    private readonly HashSet<(object Function, int Slot)> _keptSpawnedTasks = [];

    private void KeepSpawnedTask(Expr.Let let, int bindingSlot, int valueTemp, TypeRef valueType)
    {
        // A bare alias (`let u = t`) leaves the frame to the task's own binding.
        if (let.Value is Expr.Var)
        {
            return;
        }

        if (!ShouldKeepSpawnedTask(valueType, let.Body, let.Name))
        {
            return;
        }

        _ = _keptSpawnedTasks.Add((TempNoteScopeKey, bindingSlot));
        GeneralRcOwnedSlot owned = CreateSpawnedTaskOwnedSlot(valueTemp);
        _unstartedTaskSlots[let] = owned;
    }

    // A task that arrives as a function's parameter is kept like one a `let` names: each `spawn` of it
    // takes references of its own, and the parameter's frame gives its captures back at the function's
    // exit when it was only ever copied. Decided by the use the body makes of the parameter (a `spawn`,
    // a `fork`, an `await`, or one the `all`/`race`/`scope` of runs), before the body is lowered so the
    // first `spawn` of it reads the registration; the owned slot mirrors the parameter at the function's
    // entry, leaving the body and any tail-call normalization of the parameter untouched.
    private void KeepSpawnedTaskParameter(Expr.Lambda lam, int paramSlot, TypeRef paramType)
    {
        if (!ShouldKeepSpawnedTask(paramType, lam.Body, lam.ParamName))
        {
            return;
        }

        _ = _keptSpawnedTasks.Add((TempNoteScopeKey, paramSlot));
        int taskTemp = NewTemp();
        Emit(new IrInst.LoadLocal(taskTemp, paramSlot));
        _ = CreateSpawnedTaskOwnedSlot(taskTemp);
    }

    // A task bound by a match pattern (out of a list, record or tuple) is kept like one a `let` names.
    // The binding has no body of its own to check a use against, so the type decides: a pattern
    // variable whose type is settled as a Task gets the owned slot that gives its frame's captures
    // back at the binding's scope exit, and one still a type variable is only noted as a spawn could
    // keep, since releasing a frame that turns out not to be one would read past it.
    private void KeepSpawnedTaskPattern(string name, int slot, int valueTemp, TypeRef valueType)
    {
        if (!SpawnedTaskKeptEnabled
            || !GeneralRcEnabled
            || !_detachesTasks
            || !DetachedCapturesEnabled)
        {
            return;
        }

        TypeRef pruned = Prune(valueType);
        if (pruned is not TypeRef.TNamedType { Symbol.Name: "Task" }
            && pruned is not TypeRef.TVar
            && pruned is not TypeRef.TTypeParam)
        {
            return;
        }

        _ = _keptSpawnedTasks.Add((TempNoteScopeKey, slot));
        if (pruned is TypeRef.TNamedType { Symbol.Name: "Task" })
        {
            _ = CreateSpawnedTaskOwnedSlot(valueTemp);
        }
    }

    // The value is a task: named as one, or still a type variable a parameter's body has yet to pin
    // down (a parameter is registered before its body is lowered, when `spawn` of it first reads the
    // registration). The use check is what decides a parameter; the type only rules out a value that
    // is resolved to something else.
    private bool ShouldKeepSpawnedTask(TypeRef valueType, Expr? body, string name)
        => SpawnedTaskKeptEnabled
            && GeneralRcEnabled
            && _detachesTasks
            && DetachedCapturesEnabled
            && (Prune(valueType) is TypeRef.TNamedType { Symbol.Name: "Task" }
                || Prune(valueType) is TypeRef.TVar or TypeRef.TTypeParam)
            && (body is null || IsStartedInPlaceAfterSpawn(body, name));

    // The owned slot that keeps the frame of a task given to `spawn`: it holds the task pointer and is
    // released by the scope's end, by a back edge leaving the scope and by the function's exit, giving
    // the references of a frame that was only ever copied back to the captures they were given for.
    private GeneralRcOwnedSlot CreateSpawnedTaskOwnedSlot(int valueTemp)
    {
        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, valueTemp));
        var owned = new GeneralRcOwnedSlot(
            ownedSlot,
            new TypeRef.TInt(),
            _tcoCtx ?? _generalRcBackEdgeLoop,
            Branches: [.. _generalRcBranches],
            UnstartedTask: true,
            SpawnedTask: true);
        _generalRcOwnedSlots.Add(owned);
        return owned;
    }

    private bool KeepsTaskPastSpawn(Expr task)
        => task is Expr.Var name
            && Lookup(name.Name) switch
            {
                Binding.Local local => _keptSpawnedTasks.Contains((TempNoteScopeKey, local.Slot)),
                Binding.Scheme scheme => _keptSpawnedTasks.Contains((TempNoteScopeKey, scheme.Slot)),
                _ => false,
            };

    private void EmitSpawnedTaskSlotDrop(GeneralRcOwnedSlot owned)
    {
        int taskTemp = NewTemp();
        Emit(new IrInst.LoadLocal(taskTemp, owned.Slot));
        string doneLabel = NewLabel("spawned_task_done");
        Emit(new IrInst.JumpIfFalse(taskTemp, doneLabel));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        Emit(new IrInst.ReleaseUnstartedTask(taskTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    // Whether the name is used more than once, one of them a spawn, and only as the operand of a
    // `spawn`, a `fork` or an `await` of the same body: any other use may keep the task longer.
    private bool IsStartedInPlaceAfterSpawn(Expr body, string name)
    {
        int spawned = 0;
        int started = 0;
        Stack<Expr> pending = new();
        pending.Push(body);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            switch (expression)
            {
                case Expr.Await { Task: Expr.Var operand } when string.Equals(operand.Name, name, StringComparison.Ordinal):
                    started++;
                    continue;
                case Expr.Call { Arg: Expr.Var operand } call when string.Equals(operand.Name, name, StringComparison.Ordinal) && IsSpawnReference(call.Func):
                    spawned++;
                    continue;
                case Expr.Call { Arg: Expr.Var operand } call when string.Equals(operand.Name, name, StringComparison.Ordinal) && IsForkReference(call.Func):
                    started++;
                    continue;
                case Expr.Call { Func: var func } call when IsTaskRunnerReference(func):
                    // `all`, `race` and `scope` run the task they are given, as an `await` does, whether
                    // it lies bare or inside the list of tasks they collect.
                    started += CountTaskRunnerUses(call.Arg, name);
                    continue;
                case Expr.Lambda or Expr.Handle or Expr.Perform:
                case Expr.Call { Func: Expr.Var { Name: AsyncBindingName } }:
                    continue;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return spawned > 0 && spawned + started > 1 && CountNameOccurrences(body, name) == spawned + started;
    }

    // Whether `all`, `race` or `scope` runs the task: the name as the whole argument, or among the
    // tasks of the list they collect, counts as a run of its own. A nested task or closure is its own
    // body, scanned by the caller.
    private static int CountTaskRunnerUses(Expr argument, string name)
    {
        int count = 0;
        Stack<Expr> pending = new();
        pending.Push(argument);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            switch (expression)
            {
                case Expr.Var operand when string.Equals(operand.Name, name, StringComparison.Ordinal):
                    count++;
                    continue;
                case Expr.Lambda or Expr.Handle or Expr.Perform:
                case Expr.Call { Func: Expr.Var { Name: AsyncBindingName } }:
                    continue;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return count;
    }

    private bool IsTaskRunnerReference(Expr expression)
        => IsAsyncTaskReference(expression, IntrinsicKind.AsyncAll, "all")
            || IsAsyncTaskReference(expression, IntrinsicKind.AsyncRace, "race")
            || IsAsyncTaskReference(expression, IntrinsicKind.AsyncScope, "scope");

    private bool IsAsyncTaskReference(Expr expression, IntrinsicKind kind, string memberName) => expression switch
    {
        Expr.Var name => Lookup(name.Name) is Binding.Intrinsic { Kind: var bound } && bound == kind,
        Expr.QualifiedVar member => string.Equals(member.Name, memberName, StringComparison.Ordinal)
            && string.Equals(ResolveModuleAlias(member.Module), "Ashes.Task", StringComparison.Ordinal),
        _ => false,
    };

    private bool IsSpawnReference(Expr expression) => expression switch
    {
        Expr.Var name => Lookup(name.Name) is Binding.Intrinsic { Kind: IntrinsicKind.AsyncSpawn },
        Expr.QualifiedVar member => string.Equals(member.Name, "spawn", StringComparison.Ordinal)
            && string.Equals(ResolveModuleAlias(member.Module), "Ashes.Task", StringComparison.Ordinal),
        _ => false,
    };

    // The captures the frame was given a reference for when the task was made: those its teardown
    // releases, and those handed on with the result.
    private static List<CoroutineFrameSlot> GivenCaptures(IEnumerable<CoroutineFrameSlot> slots)
        => [.. slots.Where(slot => slot.Kind == CoroutineFrameSlotKind.Capture
            && slot.Type is not null
            && (slot.Ownership == CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc
                || slot.Reason == CoroutineFrameSlotReason.SharedWithTaskResult))];

    // The part of the frame dropper that answers the two requests, in front of the teardown.
    private void EmitGivenCaptureRequests(List<CoroutineFrameSlot> given, int taskTemp, int requestSlot, int zeroTemp)
    {
        if (!_detachesTasks || !SpawnedTaskKeptEnabled)
        {
            return;
        }

        EmitGivenCaptureRequest(ShareCapturesRequest, given, taskTemp, requestSlot, zeroTemp, (_, valueTemp) =>
            Emit(new IrInst.RcDup(NewTemp(), valueTemp, RuntimeManaged: true)));
        EmitGivenCaptureRequest(ReturnCapturesRequest, given, taskTemp, requestSlot, zeroTemp, (slot, valueTemp) =>
        {
            EmitRuntimeManagedChildDrop(valueTemp, slot.Type!);
            Emit(new IrInst.StoreMemOffset(taskTemp, slot.OffsetBytes, zeroTemp));
        });
    }

    private void EmitGivenCaptureRequest(
        long request,
        List<CoroutineFrameSlot> given,
        int taskTemp,
        int requestSlot,
        int zeroTemp,
        Action<CoroutineFrameSlot, int> answer)
    {
        int requestTemp = NewTemp();
        Emit(new IrInst.LoadLocal(requestTemp, requestSlot));
        int wantedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(wantedTemp, request));
        int isWantedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(isWantedTemp, requestTemp, wantedTemp));
        string otherRequest = NewLabel("frame_other_request");
        Emit(new IrInst.JumpIfFalse(isWantedTemp, otherRequest));
        foreach (CoroutineFrameSlot slot in given)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(valueTemp, taskTemp, slot.OffsetBytes));
            string next = NewLabel("frame_given_capture");
            Emit(new IrInst.JumpIfFalse(valueTemp, next));
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, next));
            answer(slot, valueTemp);
            Emit(new IrInst.Label(next));
        }

        Emit(new IrInst.Return(zeroTemp));
        Emit(new IrInst.Label(otherRequest));
    }
}
