using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

/// <summary>
/// Leak checking (compiling with ASHES_RC_LEAKCHECK=1): the program counts the reference-counted
/// cells it allocates and releases, and reports how many are still live when it ends normally or
/// through <c>Ashes.IO.exit</c>, as the line <c>ashes-rc-live N</c> on standard error. A value a
/// program keeps to its end (a top-level binding) counts as live, so a leak is told by running the
/// same work twice: every cell one more round leaves behind is leaked. The count is one
/// process-wide word updated atomically, so it is exact with worker threads too. A worker's own
/// region is reclaimed whole when the worker ends: the cells still live in it are counted down
/// first, so the line says nothing about what a worker left behind while it ran. Compiling with
/// ASHES_RC_LEAKCHECK=2 adds the total of those cells over all workers as a second line,
/// <c>ashes-rc-worker-live N</c>: a worker ends with its result and what the result reaches, and
/// whatever grows beyond that with the work it did was leaked inside it.
/// </summary>
internal static partial class LlvmCodegen
{
    private const string ReferenceCountedLiveCellsName = "__ashes_rc_live";

    private const string ReferenceCountedWorkerLiveCellsName = "__ashes_rc_worker_live";

    private static bool LeakCheckEnabled
        => Environment.GetEnvironmentVariable("ASHES_RC_LEAKCHECK") is "1" or "2";

    private static bool LeakCheckWorkerTotalEnabled
        => string.Equals(Environment.GetEnvironmentVariable("ASHES_RC_LEAKCHECK"), "2", StringComparison.Ordinal);

    private static void AddLeakCheckGlobal(LlvmTargetContext target, LlvmTypeHandle i64)
    {
        if (LeakCheckEnabled)
        {
            AddZeroInitializedI64Global(target, i64, ReferenceCountedLiveCellsName);
        }

        if (LeakCheckWorkerTotalEnabled)
        {
            AddZeroInitializedI64Global(target, i64, ReferenceCountedWorkerLiveCellsName);
        }
    }

    // The live-cell counter is updated atomically, so allocations and releases on worker threads
    // count as they do on the main thread.
    private static void EmitLeakCheckCount(LlvmCodegenState state, long delta, string name)
    {
        if (!LeakCheckEnabled)
        {
            return;
        }

        LlvmValueHandle counter = LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedLiveCellsName);
        EmitLeakCheckAdd(state, LlvmApi.ConstInt(state.I64, unchecked((ulong)delta), 1), counter, name);
    }

    private static void EmitLeakCheckAdd(LlvmCodegenState state, LlvmValueHandle delta, LlvmValueHandle counter, string name)
    {
        LlvmValueHandle address = LlvmApi.BuildPtrToInt(state.Target.Builder, counter, state.I64, name + "_live_address");
        _ = EmitAtomicFetchAdd(state, address, delta, name + "_live");
    }

    // A worker's reference-counted chunks are reclaimed whole when it ends, with every cell still
    // in them, so the counter walks them first and gives those cells back. The walk reads the chunks
    // as a run of blocks behind each chunk's header word, which holds once the worker's free-list
    // table is itself a block (EmitLeakCheckFreeListTable). A build with allocation sites lays its
    // blocks out differently and is not walked.
    private static bool LeakCheckWalksWorkerChunks => LeakCheckEnabled && !AllocationSitesEnabled;

    // The free-list table carved from the reference-counted chunk behind a dead block header (count
    // 0, size the whole block), so a walk of the chunk steps over it. Returns the table's address.
    private static LlvmValueHandle EmitLeakCheckFreeListTable(LlvmCodegenState state, string name)
    {
        ulong blockBytes = RuntimeRcFreeListTableSizeBytes + (ulong)HeapLayouts.RcHeader.SizeBytes;
        LlvmValueHandle block = EmitAllocDynamic(state, LlvmApi.ConstInt(state.I64, blockBytes, 0),
            state.RcArenaCursorSlot, state.RcArenaEndSlot);
        StoreMemory(state, block, HeapLayouts.RcHeader.ReferenceCountOffsetBytes, LlvmApi.ConstInt(state.I64, 0, 0), name + "_table_count");
        StoreMemory(state, block, HeapLayouts.RcHeader.AllocationSizeOffsetBytes, LlvmApi.ConstInt(state.I64, blockBytes, 0), name + "_table_size");
        return LlvmApi.BuildAdd(state.Target.Builder, block,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), name + "_table");
    }

    /// <summary>
    /// Subtracts from the live-cell counter every live cell in a finished worker's reference-counted
    /// chunks, before they are reclaimed. <paramref name="chunkEnd"/> is the current chunk's end, the
    /// chain the chunk release walks (footer to base, header to the previous chunk's end). A block is
    /// live when its count is a real count or the immortal sentinel; a released block's count word
    /// holds its free-list link, a region address or 0.
    /// </summary>
    private static void EmitLeakCheckForgetWorkerChunks(LlvmCodegenState state, LlvmValueHandle chunkEnd, string prefix)
    {
        if (!LeakCheckWalksWorkerChunks)
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle endSlot = LlvmApi.BuildAlloca(builder, state.I64, prefix + "_leak_end");
        LlvmValueHandle cursorSlot = LlvmApi.BuildAlloca(builder, state.I64, prefix + "_leak_cursor");
        LlvmValueHandle liveSlot = LlvmApi.BuildAlloca(builder, state.I64, prefix + "_leak_live");
        LlvmApi.BuildStore(builder, chunkEnd, endSlot);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), liveSlot);
        LlvmBasicBlockHandle chunkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_leak_chunk");
        LlvmBasicBlockHandle chunkBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_leak_chunk_body");
        LlvmBasicBlockHandle cellBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_leak_cell");
        LlvmBasicBlockHandle cellBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_leak_cell_body");
        LlvmBasicBlockHandle nextChunkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_leak_next_chunk");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_leak_done");
        LlvmApi.BuildBr(builder, chunkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, chunkBlock);
        LlvmValueHandle end = LlvmApi.BuildLoad2(builder, state.I64, endSlot, prefix + "_leak_end_value");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, end, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_leak_no_chunk"), doneBlock, chunkBodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, chunkBodyBlock);
        LlvmValueHandle chunkBase = LoadMemory(state, end, 0, prefix + "_leak_base");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, chunkBase, LlvmApi.ConstInt(state.I64, ChunkHeaderBytes, 0), prefix + "_leak_first"), cursorSlot);
        LlvmApi.BuildBr(builder, cellBlock);

        LlvmApi.PositionBuilderAtEnd(builder, cellBlock);
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, cursorSlot, prefix + "_leak_cell_at");
        LlvmValueHandle chunkTop = LlvmApi.BuildLoad2(builder, state.I64, endSlot, prefix + "_leak_top");
        LlvmValueHandle fits = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule,
            LlvmApi.BuildAdd(builder, cursor, LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), prefix + "_leak_header_end"),
            chunkTop, prefix + "_leak_fits");
        LlvmBasicBlockHandle readBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_leak_read");
        LlvmApi.BuildCondBr(builder, fits, readBlock, nextChunkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, readBlock);
        LlvmValueHandle size = LoadMemory(state, cursor, HeapLayouts.RcHeader.AllocationSizeOffsetBytes, prefix + "_leak_size");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, size, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_leak_unused"), nextChunkBlock, cellBodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, cellBodyBlock);
        EmitLeakCheckCountLiveCell(state, cursor, liveSlot, prefix);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, cursor, size, prefix + "_leak_cell_next"), cursorSlot);
        LlvmApi.BuildBr(builder, cellBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nextChunkBlock);
        EmitLeakCheckStepToPreviousChunk(state, endSlot, prefix);
        LlvmApi.BuildBr(builder, chunkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        EmitLeakCheckSubtractTally(state, liveSlot, prefix);
    }

    /// <summary>
    /// Writes <c>ashes-rc-live N</c> to standard error when leak checking is on. A Windows program
    /// that writes no output imports nothing to write the line with and leaves it out.
    /// </summary>
    private static void EmitLeakCheckReport(LlvmCodegenState state)
    {
        if (!LeakCheckEnabled
            || (!IsLinuxFlavor(state.Flavor)
                && (state.WindowsGetStdHandleImport.Ptr == 0 || state.WindowsWriteFileImport.Ptr == 0)))
        {
            return;
        }

        EmitLeakCheckLine(state, "ashes-rc-live "u8.ToArray(), ReferenceCountedLiveCellsName);
        if (LeakCheckWorkerTotalEnabled)
        {
            EmitLeakCheckLine(state, "ashes-rc-worker-live "u8.ToArray(), ReferenceCountedWorkerLiveCellsName);
        }
    }

    private static void EmitLeakCheckLine(LlvmCodegenState state, byte[] label, string counterName)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        EmitWriteStandardError(state, EmitStackByteArray(state, label), LlvmApi.ConstInt(state.I64, (ulong)label.Length, 0));
        LlvmValueHandle live = LlvmApi.BuildLoad2(builder, state.I64,
            LlvmApi.GetNamedGlobal(state.Target.Module, counterName), "leak_check_live");
        var (indexSlot, workSlot, negativeSlot, buffer, bufferType, absValue, zero) = EmitPrintIntPrologue(state, live);
        EmitLeakCheckSign(state, negativeSlot);
        LlvmBasicBlockHandle zeroBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "leak_check_zero");
        LlvmBasicBlockHandle loopCheckBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "leak_check_loop_check");
        LlvmBasicBlockHandle loopBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "leak_check_loop_body");
        LlvmBasicBlockHandle writeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "leak_check_write");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, absValue, zero, "leak_check_is_zero"), zeroBlock, loopCheckBlock);

        LlvmApi.PositionBuilderAtEnd(builder, zeroBlock);
        StoreBufferByte(state, buffer, LlvmApi.ConstInt(state.I64, 31, 0), (byte)'0');
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 1, 0), indexSlot);
        LlvmApi.BuildBr(builder, writeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopCheckBlock);
        LlvmValueHandle work = LlvmApi.BuildLoad2(builder, state.I64, workSlot, "leak_check_work");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, work, zero, "leak_check_done"), writeBlock, loopBodyBlock);
        EmitPrintIntDigitLoopBody(state, buffer, workSlot, indexSlot, work, loopCheckBlock, loopBodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, writeBlock);
        LlvmValueHandle count = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, "leak_check_count");
        LlvmValueHandle start = LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 32, 0), count, "leak_check_start");
        EmitWriteStandardError(state, GetArrayElementPointer(state, bufferType, buffer, start, "leak_check_digits"), count);
        EmitWriteStandardError(state, EmitStackByteArray(state, [10]), LlvmApi.ConstInt(state.I64, 1, 0));
    }

    private static void EmitWriteStandardError(LlvmCodegenState state, LlvmValueHandle bytePtr, LlvmValueHandle len)
    {
        if (IsLinuxFlavor(state.Flavor))
        {
            EmitLinuxSyscall(
                state,
                SyscallWrite,
                LlvmApi.ConstInt(state.I64, 2, 0),
                LlvmApi.BuildPtrToInt(state.Target.Builder, bytePtr, state.I64, "leak_check_ptr"),
                len,
                "leak_check_write");
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        _ = EmitWindowsWriteFile(
            state,
            EmitWindowsGetStdHandle(state, StdErrorHandle, "leak_check_stderr"),
            bytePtr,
            LlvmApi.BuildTrunc(builder, len, state.I32, "leak_check_length"),
            EmitEntryScratchSlot(state, state.I32, "leak_check_written"),
            "leak_check_write");
    }

    // Adds 1 to the walk's tally when the block at the cursor is live.
    private static void EmitLeakCheckCountLiveCell(LlvmCodegenState state, LlvmValueHandle cursor, LlvmValueHandle liveSlot, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle count = LoadMemory(state, cursor, HeapLayouts.RcHeader.ReferenceCountOffsetBytes, prefix + "_leak_count");
        LlvmValueHandle counted = LlvmApi.BuildAnd(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge, count, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_leak_positive"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, count, LlvmApi.ConstInt(state.I64, 1UL << 40, 0), prefix + "_leak_small"),
            prefix + "_leak_counted");
        LlvmValueHandle immortal = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count,
            LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), prefix + "_leak_immortal");
        LlvmValueHandle live = LlvmApi.BuildZExt(builder, LlvmApi.BuildOr(builder, counted, immortal, prefix + "_leak_is_live"), state.I64, prefix + "_leak_live_bit");
        LlvmApi.BuildStore(builder,
            LlvmApi.BuildAdd(builder, LlvmApi.BuildLoad2(builder, state.I64, liveSlot, prefix + "_leak_live_so_far"), live, prefix + "_leak_live_next"),
            liveSlot);
    }

    // Gives the walk's tally of live cells back to the counter.
    private static void EmitLeakCheckSubtractTally(LlvmCodegenState state, LlvmValueHandle liveSlot, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle liveTotal = LlvmApi.BuildLoad2(builder, state.I64, liveSlot, prefix + "_leak_total");
        EmitLeakCheckAdd(state, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 0, 0), liveTotal, prefix + "_leak_minus"),
            LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedLiveCellsName), prefix + "_leak_forget");
        if (LeakCheckWorkerTotalEnabled)
        {
            EmitLeakCheckAdd(state, liveTotal,
                LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedWorkerLiveCellsName), prefix + "_leak_worker_total");
        }
    }

    // Moves the walk to the chunk before the current one: the footer at the chunk's end names its
    // base, and the header word at the base names the previous chunk's end.
    private static void EmitLeakCheckStepToPreviousChunk(LlvmCodegenState state, LlvmValueHandle endSlot, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle end = LlvmApi.BuildLoad2(builder, state.I64, endSlot, prefix + "_leak_end_again");
        LlvmValueHandle chunkBase = LoadMemory(state, end, 0, prefix + "_leak_base_again");
        LlvmApi.BuildStore(builder, LoadMemory(state, chunkBase, 0, prefix + "_leak_previous"), endSlot);
    }

    // A count below zero (more releases counted than allocations: an over-release) is printed with
    // its sign.
    private static void EmitLeakCheckSign(LlvmCodegenState state, LlvmValueHandle negativeSlot)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle signBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "leak_check_sign");
        LlvmBasicBlockHandle digitsBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "leak_check_digits_start");
        LlvmValueHandle negative = LlvmApi.BuildLoad2(builder, state.I64, negativeSlot, "leak_check_negative");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, negative, LlvmApi.ConstInt(state.I64, 0, 0), "leak_check_is_negative"), signBlock, digitsBlock);
        LlvmApi.PositionBuilderAtEnd(builder, signBlock);
        EmitWriteStandardError(state, EmitStackByteArray(state, [(byte)'-']), LlvmApi.ConstInt(state.I64, 1, 0));
        LlvmApi.BuildBr(builder, digitsBlock);
        LlvmApi.PositionBuilderAtEnd(builder, digitsBlock);
    }
}
