using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

// Making a task that `spawn` detaches independent of the memory it was made in. The frame itself is
// copied into the private region by EmitSpawnTask; a forked child stays in the region of the body that
// forked it, which gives nothing back before the child ends. With that region in use, the frame dropper of a
// coroutine takes over what the frame captured, and a task that runs others (a scope, `all`, `race`)
// or an operation with a text gets copies of those in the region.
internal static partial class LlvmCodegen
{
    private const int TaskScopeBytes = 40;

    // The words of an operation task that hold a text. EmitCreateTlsServerHandshakeTask keeps the private
    // key in the last one.
    private static readonly (long State, int[] TextOffsets)[] OperationTaskTexts =
    [
        (TaskStructLayout.StateTcpConnect, [TaskStructLayout.IoArg0]),
        (TaskStructLayout.StateTlsConnect, [TaskStructLayout.IoArg0]),
        (TaskStructLayout.StateHttpGet, [TaskStructLayout.IoArg0]),
        (TaskStructLayout.StateHttpPost, [TaskStructLayout.IoArg0, TaskStructLayout.IoArg1]),
        (TaskStructLayout.StateTcpSend, [TaskStructLayout.IoArg1]),
        (TaskStructLayout.StateTlsSend, [TaskStructLayout.IoArg1]),
        (TaskStructLayout.StateTlsHandshake, [TaskStructLayout.IoArg1]),
        (TaskStructLayout.StateTlsServerHandshake, [TaskStructLayout.IoArg1, TaskStructLayout.WaitData1]),
    ];

    // A task the spawning code uses again. One that was started already is not started here: the words of
    // its frame belong to the run.
    private static LlvmValueHandle EmitSpawnKeptTask(LlvmCodegenState state, LlvmValueHandle task)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle startBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "spawn_kept_start");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "spawn_kept_done");
        LlvmValueHandle isOther = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            LoadMemory(state, task, TaskStructLayout.CoroutineFn, "spawn_kept_coroutine_fn"), LlvmApi.ConstInt(state.I64, 0, 0), "spawn_kept_is_other");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildOr(builder, isOther, EmitIsUnstartedCoroutine(state, task, "spawn_kept"), "spawn_kept_starts"), startBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, startBlock);
        LlvmValueHandle unit = EmitSpawnTask(state, task, keepsTask: true);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return unit;
    }

    private static bool EmitReleaseUnstartedTask(LlvmCodegenState state, LlvmValueHandle task)
    {
        EmitUnstartedCoroutineRequest(state, task, Lowering.ReturnCapturesRequest, "unstarted_release");
        return false;
    }

    // A forked task counts as started: its group runs it or tears it down.
    private static LlvmValueHandle EmitIsUnstartedCoroutine(LlvmCodegenState state, LlvmValueHandle task, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle isCoroutine = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            LoadMemory(state, task, TaskStructLayout.CoroutineFn, prefix + "_coroutine"), zero, prefix + "_is_coroutine");
        LlvmValueHandle forked = LlvmApi.BuildAnd(builder, LoadMemory(state, task, TaskStructLayout.LoopResetOk, prefix + "_flags"),
            LlvmApi.ConstInt(state.I64, (ulong)TaskStructLayout.SchedulerFlagForked, 0), prefix + "_forked");
        LlvmValueHandle started = LlvmApi.BuildOr(builder, LoadMemory(state, task, TaskStructLayout.StateIndex, prefix + "_state"), forked, prefix + "_started");
        return LlvmApi.BuildAnd(builder, isCoroutine, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, started, zero, prefix + "_is_unstarted"), prefix + "_is_unstarted_coroutine");
    }

    // The dropper of an operation task knows no requests, so only a coroutine's is asked.
    private static void EmitUnstartedCoroutineRequest(LlvmCodegenState state, LlvmValueHandle task, long request, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle askBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_ask");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_done");
        LlvmApi.BuildCondBr(builder, EmitIsUnstartedCoroutine(state, task, prefix), askBlock, doneBlock);
        LlvmApi.PositionBuilderAtEnd(builder, askBlock);
        EmitTaskFrameDropperCall(state, task, LlvmApi.ConstInt(state.I64, (ulong)request, 0), prefix);
        LlvmApi.BuildBr(builder, doneBlock);
        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
    }

    // The task lies in its private region, whose cursor and end are in its header.
    private static void EmitDetachSpawnedTask(LlvmCodegenState state, LlvmValueHandle task)
    {
        LlvmTypeHandle type = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64]);
        LlvmValueHandle function = GetOrEmitClosureCopyHelper(state, "__ashes_detach_spawned_task", type, static body =>
        {
            LlvmBuilderHandle builder = body.Target.Builder;
            LlvmValueHandle spawned = LlvmApi.GetParam(body.Function, 0);
            LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, body.I64, body.HeapCursorSlot, "detach_saved_cursor");
            LlvmValueHandle end = LlvmApi.BuildLoad2(builder, body.I64, body.HeapEndSlot, "detach_saved_end");
            LlvmApi.BuildStore(builder, LoadMemory(body, spawned, TaskStructLayout.ArenaCursor, "detach_own_cursor"), body.HeapCursorSlot);
            LlvmApi.BuildStore(builder, LoadMemory(body, spawned, TaskStructLayout.ArenaEnd, "detach_own_end"), body.HeapEndSlot);
            EmitDetachTaskContents(body, spawned);
            StoreMemory(body, spawned, TaskStructLayout.ArenaCursor, LlvmApi.BuildLoad2(builder, body.I64, body.HeapCursorSlot, "detach_grown_cursor"), "detach_store_cursor");
            StoreMemory(body, spawned, TaskStructLayout.ArenaEnd, LlvmApi.BuildLoad2(builder, body.I64, body.HeapEndSlot, "detach_grown_end"), "detach_store_end");
            LlvmApi.BuildStore(builder, cursor, body.HeapCursorSlot);
            LlvmApi.BuildStore(builder, end, body.HeapEndSlot);
            LlvmApi.BuildRetVoid(builder);
        });
        LlvmApi.BuildCall2(state.Target.Builder, type, function, [task], "");
    }

    /// <summary>Answers a copy of a task that has not started, in the region in use.</summary>
    private static LlvmValueHandle EmitDetachTask(LlvmCodegenState state, LlvmValueHandle task)
    {
        LlvmTypeHandle type = LlvmApi.FunctionType(state.I64, [state.I64]);
        LlvmValueHandle function = GetOrEmitClosureCopyHelper(state, "__ashes_detach_task", type, static body =>
        {
            LlvmValueHandle original = LlvmApi.GetParam(body.Function, 0);
            LlvmValueHandle size = LoadMemory(body, original, TaskStructLayout.FrameSizeBytes, "detach_frame_size");
            LlvmValueHandle copy = EmitCopyWords(body, original, size, "detach_frame");
            EmitDetachTaskContents(body, copy);
            LlvmApi.BuildRet(body.Target.Builder, copy);
        });
        return LlvmApi.BuildCall2(state.Target.Builder, type, function, [task], "detach_task");
    }

    private static LlvmValueHandle EmitCopyWords(LlvmCodegenState state, LlvmValueHandle source, LlvmValueHandle size, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle copy = EmitAllocDynamic(state, size);
        LlvmApi.BuildMemCpy(builder,
            LlvmApi.BuildIntToPtr(builder, copy, state.I8Ptr, name + "_to"), 1,
            LlvmApi.BuildIntToPtr(builder, source, state.I8Ptr, name + "_from"), 1,
            size);
        return copy;
    }

    private static void EmitDetachTaskContents(LlvmCodegenState state, LlvmValueHandle task)
    {
        LlvmTypeHandle type = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64]);
        LlvmValueHandle function = GetOrEmitClosureCopyHelper(state, "__ashes_detach_task_contents", type, EmitDetachTaskContentsBody);
        LlvmApi.BuildCall2(state.Target.Builder, type, function, [task], "");
    }

    private static void EmitDetachTaskContentsBody(LlvmCodegenState state)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle task = LlvmApi.GetParam(state.Function, 0);
        LlvmBasicBlockHandle bodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "detach_body");
        LlvmBasicBlockHandle preDetachedBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "detach_pre_detached");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "detach_done");

        // A counted copy of a task handle normalizes its contents at creation and flags them as
        // detached; a second detach would hand the captured values another reference nobody releases.
        LlvmValueHandle contentsDetached = LlvmApi.BuildAnd(builder,
            LoadMemory(state, task, TaskStructLayout.LoopResetOk, "detach_contents_flag"),
            LlvmApi.ConstInt(state.I64, (ulong)TaskStructLayout.SchedulerFlagContentsDetached, 0),
            "detach_contents_test");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, contentsDetached,
                LlvmApi.ConstInt(state.I64, 0, 0), "detach_contents_yes"),
            preDetachedBlock, bodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, preDetachedBlock);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, bodyBlock);
        EmitDetachTaskContentsKind(state, task, doneBlock);
    }

    // What each kind of task detaches: a coroutine that has not started normalizes its captures, the
    // composites and operation tasks keep what they run on.
    private static void EmitDetachTaskContentsKind(LlvmCodegenState state, LlvmValueHandle task, LlvmBasicBlockHandle doneBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle Block(string name) => LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "detach_" + name);
        LlvmBasicBlockHandle coroutineBlock = Block("coroutine");
        LlvmBasicBlockHandle captureBlock = Block("captures");
        LlvmBasicBlockHandle otherBlock = Block("other");
        LlvmBasicBlockHandle scopeBlock = Block("scope");
        LlvmBasicBlockHandle listBlock = Block("list");
        LlvmValueHandle coroutine = LoadMemory(state, task, TaskStructLayout.CoroutineFn, "detach_coroutine_fn");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, coroutine, LlvmApi.ConstInt(state.I64, 0, 0), "detach_is_coroutine"),
            coroutineBlock,
            otherBlock);

        // One that has started read its captures already.
        LlvmApi.PositionBuilderAtEnd(builder, coroutineBlock);
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, LoadMemory(state, task, TaskStructLayout.StateIndex, "detach_coroutine_state"), LlvmApi.ConstInt(state.I64, 0, 0), "detach_is_unstarted"),
            captureBlock,
            doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, captureBlock);
        EmitTaskFrameDropperCall(state, task, LlvmApi.ConstInt(state.I64, Lowering.DetachFrameRequest, 0), "detach");
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, otherBlock);
        LlvmValueHandle selector = LlvmApi.BuildSwitch(builder,
            LoadMemory(state, task, TaskStructLayout.StateIndex, "detach_state"), doneBlock, (uint)(3 + OperationTaskTexts.Length));
        LlvmApi.AddCase(selector, LlvmApi.ConstInt(state.I64, unchecked((ulong)TaskStructLayout.StateScopeComposite), 1), scopeBlock);
        LlvmApi.AddCase(selector, LlvmApi.ConstInt(state.I64, unchecked((ulong)TaskStructLayout.StateAllComposite), 1), listBlock);
        LlvmApi.AddCase(selector, LlvmApi.ConstInt(state.I64, unchecked((ulong)TaskStructLayout.StateRaceComposite), 1), listBlock);
        foreach ((long operation, int[] textOffsets) in OperationTaskTexts)
        {
            LlvmBasicBlockHandle operationBlock = Block("operation");
            LlvmApi.AddCase(selector, LlvmApi.ConstInt(state.I64, unchecked((ulong)operation), 1), operationBlock);
            LlvmApi.PositionBuilderAtEnd(builder, operationBlock);
            foreach (int textOffset in textOffsets)
            {
                EmitDetachOperationText(state, task, textOffset);
            }

            LlvmApi.BuildBr(builder, doneBlock);
        }

        LlvmApi.PositionBuilderAtEnd(builder, scopeBlock);
        EmitDetachScopedTask(state, task);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, listBlock);
        EmitDetachTaskList(state, task, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);
    }

    // A scope runs its parent task and keeps the group of the children, which is empty before it starts.
    private static void EmitDetachScopedTask(LlvmCodegenState state, LlvmValueHandle task)
    {
        LlvmValueHandle parent = EmitDetachTask(state, LoadMemory(state, task, TaskStructLayout.AwaitedTask, "detach_scope_parent"));
        LlvmValueHandle scope = EmitCopyWords(state, LoadMemory(state, task, TaskStructLayout.IoArg1, "detach_scope"), LlvmApi.ConstInt(state.I64, TaskScopeBytes, 0), "detach_scope");
        StoreMemory(state, scope, 16, task, "detach_scope_owner");
        StoreMemory(state, task, TaskStructLayout.AwaitedTask, parent, "detach_store_parent");
        StoreMemory(state, task, TaskStructLayout.IoArg0, parent, "detach_store_scope_task");
        StoreMemory(state, task, TaskStructLayout.IoArg1, scope, "detach_store_scope");
    }

    // The children of `all` and `race`: a list of tasks, each cell a head and a tail.
    private static void EmitDetachTaskList(LlvmCodegenState state, LlvmValueHandle task, LlvmBasicBlockHandle doneBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmBasicBlockHandle checkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "detach_list_check");
        LlvmBasicBlockHandle cellBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "detach_list_cell");
        LlvmValueHandle cellSlot = EmitEntryScratchSlot(state, state.I64, "detach_list_cell_slot");
        LlvmValueHandle linkSlot = EmitEntryScratchSlot(state, state.I64, "detach_list_link_slot");
        LlvmApi.BuildStore(builder, LoadMemory(state, task, TaskStructLayout.IoArg0, "detach_list"), cellSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, task, LlvmApi.ConstInt(state.I64, TaskStructLayout.IoArg0, 0), "detach_list_first_link"), linkSlot);
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, checkBlock);
        LlvmValueHandle cell = LlvmApi.BuildLoad2(builder, state.I64, cellSlot, "detach_list_cell_value");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, cell, zero, "detach_list_ends"), doneBlock, cellBlock);

        LlvmApi.PositionBuilderAtEnd(builder, cellBlock);
        LlvmValueHandle child = EmitDetachTask(state, LoadMemory(state, cell, 0, "detach_list_child"));
        LlvmValueHandle copy = EmitAlloc(state, 16);
        StoreMemory(state, copy, 0, child, "detach_list_store_child");
        StoreMemory(state, copy, 8, zero, "detach_list_store_end");
        StoreMemory(state, LlvmApi.BuildLoad2(builder, state.I64, linkSlot, "detach_list_link"), 0, copy, "detach_list_store_link");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, copy, LlvmApi.ConstInt(state.I64, 8, 0), "detach_list_next_link"), linkSlot);
        LlvmApi.BuildStore(builder, LoadMemory(state, cell, 8, "detach_list_tail"), cellSlot);
        LlvmApi.BuildBr(builder, checkBlock);
    }

    // A counted text of an operation is held by the operation itself, in its owned words.
    private static void EmitDetachOperationText(LlvmCodegenState state, LlvmValueHandle task, int offsetBytes)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle text = LoadMemory(state, task, offsetBytes, "detach_text");
        LlvmBasicBlockHandle copyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "detach_text_copy");
        LlvmBasicBlockHandle keptBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "detach_text_kept");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, EmitIsReferenceCounted(state, text, "detach_text_is_counted"), LlvmApi.ConstInt(state.I64, 0, 0), "detach_text_is_held"),
            keptBlock,
            copyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, copyBlock);
        StoreMemory(state, task, offsetBytes,
            EmitHeapStringSliceFromBytesPointer(state, GetStringBytesPointer(state, text, "detach_text_bytes"), LoadStringLength(state, text, "detach_text_length"), "detach_text_own"),
            "detach_store_text");
        LlvmApi.BuildBr(builder, keptBlock);

        LlvmApi.PositionBuilderAtEnd(builder, keptBlock);
    }
}
