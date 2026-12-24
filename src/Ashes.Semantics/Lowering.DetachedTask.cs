using Ashes.Frontend;

namespace Ashes.Semantics;

// What a task that `spawn` detaches reads of the code that made it. A detached task outlives the scope,
// the call and the round it was made in, and nothing tells that code to wait. `spawn` knows no more of
// the task than its frame, so the coroutine brings the knowledge along: called with the detach request,
// its frame dropper makes every captured value the frame does not own yet the frame's own. A counted
// value is retained and one in the arena copied into counted form; the reference lies in a word behind
// the frame, which the ordinary teardown releases when the task ends, is cancelled or is left over at
// the end of the run. A value the task's result can hold a part of is copied into the detached task's
// region instead, since the result is read behind the teardown when another task runs this one. A
// captured task is copied into the region with what it captured. A forked child outlives scopes of the
// body that forked it in the same way and is asked the same; it stays where it lies, and its region is
// the one of that body. Only programs that spawn or fork have these words.
public sealed partial class Lowering
{
    /// <summary>The second argument of a frame dropper that asks for the captures to be detached.</summary>
    internal const long DetachFrameRequest = 1;

    private static bool DetachedCapturesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DETACHEDCAPTURES") is null;

    // Whether the program names `spawn` or `fork`; known before the first function is lowered.
    private bool _detachesTasks;

    private enum DetachedCaptureKind
    {
        // A reference of the frame's own, in the owner word.
        Counted,

        // A copy in the region of the detached task.
        RegionCopy,

        // A copy in the region; the reference the frame was given for the result is released.
        RegionCopyOfGivenReference,

        // A task, copied with its frame.
        Task,

        // A record or variant around a socket or a file, moved into the region.
        MovedHolder,

        // A process: one block of four words.
        MovedProcess,
    }

    private const int ProcessBlockBytes = 32;

    // Whether a coroutine captured a value `spawn` cannot make the detached task's own: one of a type
    // nothing is known of where the task is made, or a TLS session, whose state holds its own address.
    private bool _capturesUndetachable;

    /// <summary>
    /// A captured value of a coroutine frame the detached task needs of its own: its word, its type, and
    /// the word behind the frame that holds the frame's reference (-1 when none is held).
    /// </summary>
    private sealed record DetachedCapture(int OffsetBytes, TypeRef Type, DetachedCaptureKind Kind, int OwnerOffsetBytes = -1);

    private List<DetachedCapture> PlanDetachedCaptures(
        IReadOnlyList<CoroutineFrameSlot> slots,
        IReadOnlyList<TypeRef>? captureTypes,
        TypeRef resultType,
        HashSet<int> capturesSharedWithResult,
        ref int frameSizeBytes)
    {
        List<DetachedCapture> captures = [];
        if (!_detachesTasks || captureTypes is null || !DetachedCapturesEnabled)
        {
            return captures;
        }

        foreach (CoroutineFrameSlot slot in slots)
        {
            if (slot.Kind != CoroutineFrameSlotKind.Capture || slot.Ownership == CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc)
            {
                continue;
            }

            TypeRef type = Prune(captureTypes[slot.SourceIndex]);
            if (IsResourceBearing(type))
            {
                PlanDetachedResource(slot.OffsetBytes, type, captures);
                continue;
            }

            bool givenForResult = slot.Reason == CoroutineFrameSlotReason.SharedWithTaskResult;
            if (type is TypeRef.TNamedType { Symbol.Name: "Task" })
            {
                captures.Add(new DetachedCapture(slot.OffsetBytes, type, DetachedCaptureKind.Task));
            }
            else if (CanArenaReset(type))
            {
                continue;
            }
            else if (type is not TypeRef.TFun && !IsGeneralRcAdmissible(type))
            {
                _capturesUndetachable = true;
            }
            else if (EmitDeepCopyIsComplete(type)
                && (givenForResult
                    || (capturesSharedWithResult.Contains(slot.SourceIndex) && ResultTypeMayHoldPartOf(Prune(resultType), type))))
            {
                captures.Add(new DetachedCapture(
                    slot.OffsetBytes,
                    type,
                    givenForResult ? DetachedCaptureKind.RegionCopyOfGivenReference : DetachedCaptureKind.RegionCopy));
            }
            else if (!givenForResult)
            {
                captures.Add(new DetachedCapture(slot.OffsetBytes, type, DetachedCaptureKind.Counted, frameSizeBytes));
                frameSizeBytes += 8;
            }
        }

        return captures;
    }

    // The resource itself moves into the detached task, which closes it; only the memory around it is
    // left behind.
    private void PlanDetachedResource(int offsetBytes, TypeRef type, List<DetachedCapture> captures)
    {
        if (type is TypeRef.TNamedType { Symbol.Name: "Process" })
        {
            captures.Add(new DetachedCapture(offsetBytes, type, DetachedCaptureKind.MovedProcess));
            return;
        }

        _deepCopyMovesDescriptors = true;
        bool movable = EmitDeepCopyIsComplete(type);
        _deepCopyMovesDescriptors = false;
        if (!movable)
        {
            _capturesUndetachable = true;
        }
        else if (type is not TypeRef.TNamedType { Symbol.Constructors.Count: 0 })
        {
            captures.Add(new DetachedCapture(offsetBytes, type, DetachedCaptureKind.MovedHolder));
        }
    }

    // What only the whole program settles, once its last function is lowered.
    private void FinishFunctions(IrFunction entry)
    {
        FinishClosureMarks(entry);
        KeepMemoryOfLoopsSpawningUndetachable(_funcs.Append(entry));
    }

    // A loop that spawns gives a round's memory back like any other, since what it spawned holds none of
    // it; but not in a program where a task may hold a value `spawn` could not make its own.
    private void KeepMemoryOfLoopsSpawningUndetachable(IEnumerable<IrFunction> functions)
    {
        if (!_capturesUndetachable)
        {
            return;
        }

        foreach (IrFunction function in functions)
        {
            for (int index = 0; index < function.Instructions.Count; index++)
            {
                if (function.Instructions[index] is IrInst.CreateTask { LoopSpawns: true } create)
                {
                    function.Instructions[index] = create with { LoopResetEligible = false };
                }
            }
        }
    }

    private static IEnumerable<CoroutineFrameSlot> DetachedCaptureOwners(IEnumerable<DetachedCapture> captures)
        => captures
            .Where(capture => capture.OwnerOffsetBytes >= 0)
            .Select(capture => new CoroutineFrameSlot(
                capture.OwnerOffsetBytes,
                CoroutineFrameSlotKind.SavedLocal,
                SourceIndex: -1,
                CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc,
                OrdinaryHeapChildDropKind.None,
                capture.Type,
                TypeName: null,
                MayBeEmpty: capture.Type is TypeRef.TList,
                CoroutineFrameSlotReason.ContractOwnedSlot,
                Location: null));

    // The part of the frame dropper that answers the detach request, in front of the teardown.
    private void EmitDetachCaptures(IReadOnlyList<DetachedCapture> captures, int taskTemp, int requestSlot, int zeroTemp)
    {
        if (captures.Count == 0)
        {
            return;
        }

        int requestTemp = NewTemp();
        Emit(new IrInst.LoadLocal(requestTemp, requestSlot));
        int detachTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(detachTemp, DetachFrameRequest));
        int isDetachTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(isDetachTemp, requestTemp, detachTemp));
        string otherRequest = NewLabel("frame_not_detached");
        Emit(new IrInst.JumpIfFalse(isDetachTemp, otherRequest));
        foreach (DetachedCapture capture in captures)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(valueTemp, taskTemp, capture.OffsetBytes));
            string next = NewLabel("frame_capture_detached");
            Emit(new IrInst.JumpIfFalse(valueTemp, next));
            int ownTemp = EmitDetachedValue(capture, valueTemp);
            if (capture.OwnerOffsetBytes >= 0)
            {
                Emit(new IrInst.StoreMemOffset(taskTemp, capture.OwnerOffsetBytes, ownTemp));
            }

            Emit(new IrInst.StoreMemOffset(taskTemp, capture.OffsetBytes, ownTemp));
            Emit(new IrInst.Label(next));
        }

        Emit(new IrInst.Return(zeroTemp));
        Emit(new IrInst.Label(otherRequest));
    }

    // A counted holder came with the reference of the code that gave its resource away.
    private int EmitMovedHolder(int valueTemp, TypeRef type)
    {
        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, valueTemp));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
        string copyLabel = NewLabel("moved_holder_copy");
        string doneLabel = NewLabel("moved_holder_done");
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        Emit(new IrInst.StoreLocal(slot, EmitDeepCopy(valueTemp, type)));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, slot));
        return resultTemp;
    }

    private int EmitDetachedValue(DetachedCapture capture, int valueTemp)
    {
        switch (capture.Kind)
        {
            case DetachedCaptureKind.Counted:
                return EmitRuntimeManagedTcoDeepCopy(valueTemp, capture.Type);
            case DetachedCaptureKind.Task:
                int taskTemp = NewTemp();
                Emit(new IrInst.DetachTask(taskTemp, valueTemp));
                return taskTemp;
            case DetachedCaptureKind.MovedProcess:
                int blockTemp = NewTemp();
                Emit(new IrInst.CopyOutArena(blockTemp, valueTemp, ProcessBlockBytes, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
                return blockTemp;
            case DetachedCaptureKind.MovedHolder:
                return EmitMovedHolder(valueTemp, capture.Type);
            default:
                int copyTemp = EmitDeepCopy(valueTemp, capture.Type);
                if (capture.Kind == DetachedCaptureKind.RegionCopyOfGivenReference)
                {
                    EmitContractOwnedFrameSlotDrop(valueTemp, capture.Type);
                }

                return copyTemp;
        }
    }
}
