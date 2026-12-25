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
        => Environment.GetEnvironmentVariable("GRC_NO_SPAWNEDTASKKEPT") is null;

    // The binding slots of the tasks named past their spawn.
    private readonly HashSet<(object Function, int Slot)> _keptSpawnedTasks = [];

    private void KeepSpawnedTask(Expr.Let let, int bindingSlot, int valueTemp, TypeRef valueType)
    {
        if (!SpawnedTaskKeptEnabled
            || !GeneralRcEnabled
            || !_detachesTasks
            || !DetachedCapturesEnabled
            || Prune(valueType) is not TypeRef.TNamedType { Symbol.Name: "Task" }
            || let.Value is Expr.Var
            || !IsStartedInPlaceAfterSpawn(let.Body, let.Name))
        {
            return;
        }

        _ = _keptSpawnedTasks.Add((TempNoteScopeKey, bindingSlot));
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
        _unstartedTaskSlots[let] = owned;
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
