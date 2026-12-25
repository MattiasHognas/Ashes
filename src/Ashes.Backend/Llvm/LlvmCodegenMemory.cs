using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;
using static Ashes.Semantics.IrInst;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmCodegen
{
    /// <summary>
    /// Names a constant global by its content, so the same constant gets the same name in every
    /// module of a program (the partitions of a parallel build share one definition of it) and
    /// different constants never collide.
    /// </summary>
    private static string GlobalConstantName(string prefix, IReadOnlyList<byte> bytes)
    {
        byte[] content = bytes as byte[] ?? [.. bytes];
        byte[] hash = System.Security.Cryptography.SHA256.HashData(content);
        return $".{prefix}_{Convert.ToHexStringLower(hash.AsSpan(0, 16))}";
    }

    /// <summary>
    /// Creates a module-level global constant byte array and returns a pointer
    /// to its first element. The global is marked internal linkage, constant,
    /// and unnamed_addr so LLVM can merge duplicates and place it in .rodata.
    /// </summary>
    private static LlvmValueHandle CreateGlobalConstantBytes(LlvmCodegenState state, IReadOnlyList<byte> bytes, string prefix)
    {
        LlvmTypeHandle arrayType = LlvmApi.ArrayType2(state.I8, (ulong)bytes.Count);

        // Build constant initializer: [N x i8] c"..."
        var elements = new LlvmValueHandle[bytes.Count];
        for (int i = 0; i < bytes.Count; i++)
        {
            elements[i] = LlvmApi.ConstInt(state.I8, bytes[i], 0);
        }

        LlvmValueHandle constArray = LlvmApi.ConstArray2(state.I8, elements);

        // Create a global variable with the constant data
        LlvmValueHandle global = LlvmApi.AddGlobal(state.Target.Module, arrayType, GlobalConstantName(prefix, bytes));
        LlvmApi.SetInitializer(global, constArray);
        LlvmApi.SetLinkage(global, LlvmLinkage.Internal);
        LlvmApi.SetGlobalConstant(global, 1);
        LlvmApi.SetUnnamedAddr(global, 1); // LocalUnnamedAddr

        // Return pointer to the first byte
        return LlvmApi.BuildGEP2(state.Target.Builder,
            arrayType,
            global,
            [LlvmApi.ConstInt(state.I64, 0, 0), LlvmApi.ConstInt(state.I64, 0, 0)],
            prefix + "_ptr");
    }

    /// <summary>
    /// Allocates a fixed-size scratch stack slot in the function's entry block, then restores the
    /// builder to its previous position. Every <c>alloca</c> belongs in the entry block: a
    /// fixed-size alloca emitted in a non-entry block (for example inside a TCO loop body) is
    /// lowered by LLVM as a runtime stack-pointer adjustment that is only reclaimed by the function
    /// returning or an <c>llvm.stackrestore</c>, so one emitted per loop iteration leaks the whole
    /// native stack. An entry-block alloca is a single fixed frame slot, reused every iteration.
    /// -O2 promotes a slot whose address never escapes into a register, but a slot handed to a
    /// syscall or a foreign call (a timespec, an epoll event, a socket address) stays a dynamic
    /// alloca at every optimization level, so the async scheduler loop needs these too. These
    /// slots are always written before they are read at their use site, so reusing the one slot
    /// across iterations is safe.
    /// </summary>
    private static LlvmValueHandle EmitEntryScratchSlot(LlvmCodegenState state, LlvmTypeHandle type, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        // Positioning the builder before an instruction also adopts that instruction's debug
        // location, and the entry-block allocas carry none; restore the caller's location afterwards
        // so the instructions emitted next keep the source line of the IR instruction they belong to.
        LlvmMetadataHandle savedLocation = LlvmApi.GetCurrentDebugLocation2(builder);
        // The current function is whatever owns the builder's insert block — not necessarily
        // state.Function, since some runtime helpers are synthesized into their own function while
        // state still refers to the outer one; hoisting into state.Function's entry block there
        // would create a cross-function reference.
        LlvmValueHandle currentFunction = LlvmApi.GetBasicBlockParent(savedBlock);
        LlvmBasicBlockHandle entryBlock = LlvmApi.GetEntryBasicBlock(currentFunction);
        LlvmValueHandle firstInstruction = LlvmApi.GetFirstInstruction(entryBlock);
        if (firstInstruction.Ptr != 0)
        {
            LlvmApi.PositionBuilderBefore(builder, firstInstruction);
        }
        else
        {
            LlvmApi.PositionBuilderAtEnd(builder, entryBlock);
        }

        LlvmApi.SetCurrentDebugLocation2(builder, default);
        LlvmValueHandle slot = LlvmApi.BuildAlloca(builder, type, name);
        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        LlvmApi.SetCurrentDebugLocation2(builder, savedLocation);
        return slot;
    }

    private static LlvmValueHandle EmitAlloc(LlvmCodegenState state, int sizeBytes)
        => EmitAlloc(state, sizeBytes, state.HeapCursorSlot, state.HeapEndSlot);

    /// <summary>
    /// Returns the address (as i64) of a zero-initialized, process-lifetime BSS buffer of
    /// <paramref name="sizeBytes"/>, uniquely identified by <paramref name="name"/>. Unlike
    /// <see cref="EmitAlloc(LlvmCodegenState,int)"/>, this storage lives outside any arena, so the
    /// async loop's per-iteration (TCO back-edge) arena reset never reclaims it. Use for true
    /// process singletons — the TLS runtime context, server config, and certified key — which are
    /// built once, cached in globals, and referenced again on later connections after the accept
    /// loop has reset the main arena. Zero init matches the mbedtls_*_init contract.
    /// </summary>
    private static LlvmValueHandle EmitTlsSingletonStorage(LlvmCodegenState state, string name, int sizeBytes)
    {
        LlvmTargetContext target = state.Target;
        LlvmTypeHandle bufferType = LlvmApi.ArrayType2(state.I8, (ulong)AlignRuntimeSize(sizeBytes));
        LlvmValueHandle global = target.GetOrAddNamedGlobal(name, () =>
        {
            LlvmValueHandle g = LlvmApi.AddGlobal(target.Module, bufferType, name);
            LlvmApi.SetInitializer(g, LlvmApi.ConstNull(bufferType));
            LlvmApi.SetLinkage(g, LlvmLinkage.Internal);
            return g;
        });
        return LlvmApi.BuildPtrToInt(target.Builder, global, state.I64, name + "_addr");
    }

    /// <summary>
    /// Bump-allocates from the arena identified by <paramref name="cursorSlot"/>/<paramref name="endSlot"/>
    /// — the main arena by default, or the persistent to-space (see <see cref="IrInst.AllocAdtToSpace"/>).
    /// Both arenas share the chunk format and grow logic; they differ only in which cursor/end pair is
    /// bumped and (for to-space) that they are never reset by the TCO back-edge.
    /// </summary>
    private static LlvmValueHandle EmitAlloc(LlvmCodegenState state, int sizeBytes, LlvmValueHandle cursorSlot, LlvmValueHandle endSlot)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle sizeConst = LlvmApi.ConstInt(state.I64, (ulong)AlignRuntimeSize(sizeBytes), 0);
        EmitHeapEnsureSpace(state, sizeConst, cursorSlot, endSlot);
        // After EnsureSpace the cursor points to valid space in the current chunk.
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, cursorSlot, "heap_cursor_value");
        LlvmValueHandle nextCursor = LlvmApi.BuildAdd(builder, cursor, sizeConst, "heap_cursor_next");
        LlvmApi.BuildStore(builder, nextCursor, cursorSlot);
        return cursor;
    }

    private static LlvmValueHandle EmitAllocAdtToSpace(LlvmCodegenState state, int tag, int fieldCount, bool tagless = false)
    {
        LlvmValueHandle ptr = EmitAlloc(state, HeapLayouts.AdtLayout(tagless).AllocationSizeBytes(fieldCount), state.ToSpaceCursorSlot, state.ToSpaceEndSlot);
        StoreAdtTag(state, ptr, tag, tagless, $"tospace_adt_tag_{tag}");
        return ptr;
    }

    private static LlvmValueHandle EmitStackAlloc(LlvmCodegenState state, int sizeBytes, string name)
    {
        // AllocStack is a genuine per-execution dynamic stack allocation, bracketed by the TCO
        // loop's SaveStackPointer/RestoreStackPointer; it must stay at the current insertion point,
        // not be hoisted to the entry block like the fixed scratch slots.
        int alignedSizeBytes = AlignRuntimeSize(sizeBytes);
        LlvmTypeHandle bufferType = LlvmApi.ArrayType2(state.I64, (ulong)(alignedSizeBytes / 8));
        LlvmValueHandle bufferPtr = LlvmApi.BuildAlloca(state.Target.Builder, bufferType, name);
        LlvmValueHandle bytePtr = LlvmApi.BuildBitCast(state.Target.Builder, bufferPtr, state.I8Ptr, name + "_i8");
        return LlvmApi.BuildPtrToInt(state.Target.Builder, bytePtr, state.I64, name + "_addr");
    }

    private static int AlignRuntimeSize(int sizeBytes)
    {
        return (sizeBytes + 7) & ~7;
    }

    private const ulong RuntimeRcMaxCachedBlockSizeBytes = 4096;
    private const ulong RuntimeRcFreeListTableSizeBytes = RuntimeRcMaxCachedBlockSizeBytes + 8;

    // Refcount sentinel for an "immortal" runtime-managed value — one with no real RC allocation
    // behind it (currently: a static string-literal constant, see EmitHeapStringLiteral). A genuine
    // refcount only ever holds a small positive count, so this value can never collide with one in
    // ordinary operation. Deliberately NOT ulong.MaxValue (i.e. -1): that is exactly the bit pattern
    // an accidental refcount underflow (0 - 1, from an unrelated over-release elsewhere) would also
    // produce, which would misidentify a corrupted real allocation as "immortal" and silently skip
    // its release instead of surfacing the underlying bug. This value sits far from both 0 and any
    // realistic count in either direction, so neither overflow nor underflow drift can reach it.
    // EmitRuntimeRcDup/EmitRuntimeRcDrop/EmitRuntimeDropReuse recognize it and treat the dup/drop as
    // a no-op instead of reading or writing a header that was never actually allocated.
    private const ulong RuntimeRcImmortalSentinel = 1UL << 62;

    private static LlvmValueHandle EmitAllocAdt(LlvmCodegenState state, int tag, int fieldCount, bool runtimeManaged = false, bool tagless = false)
    {
        if (runtimeManaged && fieldCount == 0 && !tagless)
        {
            return EmitImmortalNullaryAdt(state, tag);
        }

        int valueSizeBytes = HeapLayouts.AdtLayout(tagless).AllocationSizeBytes(fieldCount);
        LlvmValueHandle ptr = runtimeManaged
            ? EmitRuntimeRcAlloc(state, valueSizeBytes, "rc_adt")
            : EmitAlloc(state, valueSizeBytes);

        StoreAdtTag(state, ptr, tag, tagless, $"adt_tag_{tag}");
        return ptr;
    }

    /// <summary>
    /// A reference-counted nullary constructor: one cell per tag, allocated inside the
    /// reference-counted region the first time it is needed and marked immortal, so every later
    /// use shares it, retains and releases skip it, and a uniqueness test never lets it be reused in
    /// place. It carries nothing but its tag, so sharing it is unobservable.
    /// </summary>
    private static LlvmValueHandle EmitImmortalNullaryAdt(LlvmCodegenState state, int tag)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        string name = "__ashes_rc_nullary_" + tag.ToString(System.Globalization.CultureInfo.InvariantCulture);
        LlvmValueHandle slot = state.Target.GetOrAddNamedGlobal(name, () =>
        {
            LlvmValueHandle global = LlvmApi.AddGlobal(state.Target.Module, state.I64, name);
            LlvmApi.SetInitializer(global, LlvmApi.ConstInt(state.I64, 0, 0));
            LlvmApi.SetLinkage(global, LlvmLinkage.Internal);
            return global;
        });
        LlvmValueHandle cached = EmitLoadPublishedWord(state, slot, "rc_nullary_cached");
        LlvmValueHandle missing = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, cached,
            LlvmApi.ConstInt(state.I64, 0, 0), "rc_nullary_missing");
        LlvmBasicBlockHandle createBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "rc_nullary_create");
        LlvmBasicBlockHandle readyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "rc_nullary_ready");
        LlvmApi.BuildCondBr(builder, missing, createBlock, readyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, createBlock);
        LlvmValueHandle created = EmitImmortalRegionCell(state, HeapLayouts.AdtLayout(tagless: false).AllocationSizeBytes(0), "rc_nullary");
        StoreAdtTag(state, created, tag, tagless: false, "rc_nullary_tag");
        EmitPublishWord(state, created, slot, "rc_nullary_publish");
        LlvmApi.BuildBr(builder, readyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, readyBlock);
        return EmitLoadPublishedWord(state, slot, "rc_nullary");
    }

    /// <summary>
    /// A cell that lives as long as the program, on a page of the reference-counted region of its
    /// own, outside every thread's chunks: a worker that allocates it must not free it with its
    /// chunks when it exits. Its count is the immortal sentinel, so retains and releases skip it,
    /// a uniqueness test never reuses it, and the leak count leaves it out.
    /// </summary>
    private static LlvmValueHandle EmitImmortalRegionCell(LlvmCodegenState state, int valueSizeBytes, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle cellBase = EmitAllocateReferenceCountedOsMemory(state, LlvmApi.ConstInt(state.I64, 4096, 0), prefix + "_page");
        StoreMemory(state, cellBase, HeapLayouts.RcHeader.AllocationSizeOffsetBytes,
            LlvmApi.ConstInt(state.I64, (ulong)AlignRuntimeSize(valueSizeBytes + HeapLayouts.RcHeader.SizeBytes), 0), prefix + "_size");
        StoreMemory(state, cellBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
            LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), prefix + "_immortal");
        return LlvmApi.BuildAdd(builder, cellBase,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), prefix + "_value");
    }

    /// <summary>
    /// Writes a fresh cell's constructor tag. A tagless cell (single-constructor layout) has no tag
    /// word, so there is nothing to write: its tag is the compile-time constant every reader of
    /// that cell already knows.
    /// </summary>
    private static void StoreAdtTag(LlvmCodegenState state, LlvmValueHandle adtPtr, int tag, bool tagless, string name)
    {
        if (tagless)
        {
            return;
        }

        StoreMemory(state, adtPtr, GetAdtTagOffsetBytes(), LlvmApi.ConstInt(state.I64, (ulong)tag, 0), name);
    }

    private static LlvmValueHandle EmitRuntimeRcAlloc(LlvmCodegenState state, int valueSizeBytes, string name)
    {
        int allocationSizeBytes = AllocationSiteAlignedSize(HeapLayouts.RcHeader.TotalAllocationSizeBytes(valueSizeBytes));
        LlvmValueHandle allocationSize = LlvmApi.ConstInt(state.I64, (ulong)allocationSizeBytes, 0);
        LlvmValueHandle allocationBase = EmitAcquireRuntimeRcBlock(state, allocationSize, name);
        EmitHeapChunkInitCheck(state, allocationBase);
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
            LlvmApi.ConstInt(state.I64, 1, 0), name + "_count");
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.AllocationSizeOffsetBytes,
            AllocationSiteHeaderSizeWord(state, allocationSize, name), name + "_size");
        return LlvmApi.BuildAdd(state.Target.Builder, allocationBase,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), name + "_value");
    }

    private static LlvmValueHandle EmitRuntimeRcAllocDynamic(
        LlvmCodegenState state,
        LlvmValueHandle valueSizeBytes,
        string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle allocationSize = AlignRuntimeSize(
            state,
            LlvmApi.BuildAdd(
                builder,
                valueSizeBytes,
                LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0),
                name + "_total_size"),
            name + "_aligned_size");
        allocationSize = AllocationSiteAlignedSize(state, allocationSize, name);
        LlvmValueHandle allocationBase = EmitAcquireRuntimeRcBlock(state, allocationSize, name);
        EmitHeapChunkInitCheck(state, allocationBase);
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
            LlvmApi.ConstInt(state.I64, 1, 0), name + "_count");
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.AllocationSizeOffsetBytes,
            AllocationSiteHeaderSizeWord(state, allocationSize, name), name + "_size");
        return LlvmApi.BuildAdd(builder, allocationBase,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), name + "_value");
    }

    private static LlvmValueHandle EmitAcquireRuntimeRcBlock(
        LlvmCodegenState state,
        LlvmValueHandle allocationSize,
        string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, name + "_result_slot");
        LlvmValueHandle freeListSlotAddress = EmitEntryScratchSlot(state, state.I64, name + "_free_bin_slot");
        LlvmValueHandle useCache = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule,
            allocationSize,
            LlvmApi.ConstInt(state.I64, RuntimeRcMaxCachedBlockSizeBytes, 0),
            name + "_use_cache");
        LlvmBasicBlockHandle cachedBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, name + "_cached");
        LlvmBasicBlockHandle reuseBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, name + "_reuse");
        LlvmBasicBlockHandle freshSmallBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, name + "_fresh_small");
        LlvmBasicBlockHandle freshLargeBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, name + "_fresh_large");
        LlvmBasicBlockHandle initializeBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, name + "_initialize");
        LlvmApi.BuildCondBr(builder, useCache, cachedBlock, freshLargeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, cachedBlock);
        LlvmValueHandle freeListSlot = EmitRuntimeRcFreeListBinSlot(state, allocationSize, name);
        LlvmApi.BuildStore(builder,
            LlvmApi.BuildPtrToInt(builder, freeListSlot, state.I64, name + "_free_bin_addr"),
            freeListSlotAddress);
        LlvmValueHandle candidate = LlvmApi.BuildLoad2(builder, state.I64, freeListSlot, name + "_candidate");
        LlvmValueHandle candidateIsNull = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, candidate,
            LlvmApi.ConstInt(state.I64, 0, 0), name + "_candidate_null");
        LlvmApi.BuildCondBr(builder, candidateIsNull, freshSmallBlock, reuseBlock);

        LlvmApi.PositionBuilderAtEnd(builder, reuseBlock);
        LlvmValueHandle storedFreeListSlotAddress = LlvmApi.BuildLoad2(
            builder, state.I64, freeListSlotAddress, name + "_stored_free_bin_addr");
        LlvmValueHandle storedFreeListSlot = LlvmApi.BuildIntToPtr(
            builder, storedFreeListSlotAddress, state.I64Ptr, name + "_stored_free_bin");
        LlvmValueHandle next = LoadMemory(state, candidate,
            HeapLayouts.RcHeader.ReferenceCountOffsetBytes, name + "_reuse_next");
        LlvmApi.BuildStore(builder, next, storedFreeListSlot);
        LlvmApi.BuildStore(builder, candidate, resultSlot);
        LlvmApi.BuildBr(builder, initializeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, freshSmallBlock);
        LlvmValueHandle freshSmall = AllocationSitesEnabled
            ? EmitAllocationSiteFreshSmall(state, allocationSize, name)
            : EmitAllocDynamic(state, allocationSize, state.RcArenaCursorSlot, state.RcArenaEndSlot);
        LlvmApi.BuildStore(builder, freshSmall, resultSlot);
        LlvmApi.BuildBr(builder, initializeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, freshLargeBlock);
        LlvmValueHandle freshLarge = AllocationSitesEnabled
            ? EmitAllocationSiteFreshLarge(state, allocationSize, name)
            : EmitAllocateReferenceCountedOsMemory(state, allocationSize, name + "_os");
        LlvmApi.BuildStore(builder, freshLarge, resultSlot);
        LlvmApi.BuildBr(builder, initializeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, initializeBlock);
        EmitLeakCheckCount(state, 1, name);
        LlvmValueHandle acquired = LlvmApi.BuildLoad2(builder, state.I64, resultSlot, name + "_base");
        EmitRecordAllocationSite(state, acquired, name);
        return acquired;
    }

    private static LlvmValueHandle EmitRuntimeRcFreeListBinSlot(
        LlvmCodegenState state,
        LlvmValueHandle allocationSize,
        string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle tableSlot = EmitEntryScratchSlot(state, state.I64, name + "_free_table_slot");
        LlvmValueHandle table = LlvmApi.BuildLoad2(builder, state.I64, state.RcFreeListSlot, name + "_free_table");
        LlvmValueHandle tableIsNull = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, table,
            LlvmApi.ConstInt(state.I64, 0, 0), name + "_free_table_null");
        LlvmBasicBlockHandle allocateBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, name + "_free_table_allocate");
        LlvmBasicBlockHandle readyBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, name + "_free_table_ready");
        LlvmApi.BuildStore(builder, table, tableSlot);
        LlvmApi.BuildCondBr(builder, tableIsNull, allocateBlock, readyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, allocateBlock);
        LlvmValueHandle allocatedTable = LeakCheckWalksWorkerChunks
            ? EmitLeakCheckFreeListTable(state, name)
            : EmitAllocDynamic(
                state,
                LlvmApi.ConstInt(state.I64, (ulong)AllocationSiteAlignedSize((int)RuntimeRcFreeListTableSizeBytes), 0),
                state.RcArenaCursorSlot,
                state.RcArenaEndSlot);
        LlvmApi.BuildStore(builder, allocatedTable, state.RcFreeListSlot);
        LlvmApi.BuildStore(builder, allocatedTable, tableSlot);
        LlvmApi.BuildBr(builder, readyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, readyBlock);
        LlvmValueHandle readyTable = LlvmApi.BuildLoad2(builder, state.I64, tableSlot, name + "_free_table_value");
        LlvmValueHandle binAddress = LlvmApi.BuildAdd(builder, readyTable, allocationSize, name + "_free_bin_addr");
        return LlvmApi.BuildIntToPtr(builder, binAddress, state.I64Ptr, name + "_free_bin");
    }

    private static LlvmValueHandle EmitRuntimeRcDup(LlvmCodegenState state, LlvmValueHandle valuePtr)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // A value outside the reference-counted region — a scalar word, an arena cell — carries no
        // header to increment: the dup passes the value through unchanged. The release side keeps
        // the same contract (see EmitRuntimeRcDrop), so a duplicate of any value balances.
        LlvmValueHandle isCounted = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            EmitIsReferenceCounted(state, valuePtr, "rc_dup_in_region"),
            LlvmApi.ConstInt(state.I64, 0, 0), "rc_dup_counted");
        LlvmBasicBlockHandle headerBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_dup_header");
        LlvmBasicBlockHandle mergeBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_dup_merge");
        LlvmApi.BuildCondBr(builder, isCounted, headerBlock, mergeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, headerBlock);
        LlvmValueHandle allocationBase = LlvmApi.BuildSub(builder, valuePtr,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "rc_dup_base");
        LlvmValueHandle count = EmitLoadOwnedReferenceCount(state, allocationBase, "rc_dup_count");
        // An immortal value (see RuntimeRcImmortalSentinel/EmitHeapStringLiteral) has no real
        // refcount to increment — treat the dup as a no-op rather than writing to its header.
        LlvmValueHandle isImmortal = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count,
            LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), "rc_dup_immortal");
        LlvmBasicBlockHandle incBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_dup_inc");
        LlvmApi.BuildCondBr(builder, isImmortal, mergeBlock, incBlock);

        LlvmApi.PositionBuilderAtEnd(builder, incBlock);
        EmitFreedCellCheck(state, count, "rc_dup");
        LlvmValueHandle incremented = LlvmApi.BuildAdd(builder, count,
            LlvmApi.ConstInt(state.I64, 1, 0), "rc_dup_incremented");
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
            incremented, "rc_dup_store");
        LlvmApi.BuildBr(builder, mergeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, mergeBlock);
        return valuePtr;
    }

    /// <summary>
    /// Reads the reference count out of a runtime-managed value's <see cref="HeapLayouts.RcHeader"/>.
    /// The value must carry one — an empty list is the null pointer and does not, which is what
    /// <see cref="IrInst.RcIsUnique.MayBeEmpty"/> exists to say.
    /// </summary>
    private static LlvmValueHandle EmitRuntimeRcCount(LlvmCodegenState state, LlvmValueHandle valuePtr, string name)
    {
        LlvmValueHandle allocationBase = LlvmApi.BuildSub(state.Target.Builder, valuePtr,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), name + "_base");
        return EmitLoadOwnedReferenceCount(state, allocationBase, name + "_count");
    }

    private static LlvmValueHandle EmitRuntimeRcIsUnique(LlvmCodegenState state, LlvmValueHandle valuePtr)
    {
        LlvmValueHandle count = EmitRuntimeRcCount(state, valuePtr, "rc_unique");
        return LlvmApi.BuildICmp(state.Target.Builder, LlvmIntPredicate.Eq, count,
            LlvmApi.ConstInt(state.I64, 1, 0), "rc_is_unique");
    }

    private static bool EmitRuntimeRcDrop(LlvmCodegenState state, LlvmValueHandle valuePtr)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // A value outside the reference-counted region has no header to decrement and nothing to
        // release: the drop is a no-op, mirroring the dup's pass-through (see EmitRuntimeRcDup).
        LlvmValueHandle isCounted = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            EmitIsReferenceCounted(state, valuePtr, "rc_drop_in_region"),
            LlvmApi.ConstInt(state.I64, 0, 0), "rc_drop_counted");
        LlvmBasicBlockHandle headerBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_drop_header");
        LlvmBasicBlockHandle continueBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_drop_continue");
        LlvmApi.BuildCondBr(builder, isCounted, headerBlock, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, headerBlock);
        LlvmValueHandle allocationBase = LlvmApi.BuildSub(builder, valuePtr,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "rc_drop_base");
        LlvmValueHandle count = EmitLoadOwnedReferenceCount(state, allocationBase, "rc_drop_count");
        LlvmValueHandle isImmortal = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count,
            LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), "rc_drop_immortal");
        LlvmValueHandle isLast = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count,
            LlvmApi.ConstInt(state.I64, 1, 0), "rc_drop_last");
        LlvmBasicBlockHandle checkLastBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_drop_check_last");
        LlvmBasicBlockHandle releaseBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_drop_release");
        LlvmBasicBlockHandle retainBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_drop_retain");
        LlvmApi.BuildCondBr(builder, isImmortal, continueBlock, checkLastBlock);

        LlvmApi.PositionBuilderAtEnd(builder, checkLastBlock);
        EmitFreedCellCheck(state, count, "rc_drop");
        LlvmApi.BuildCondBr(builder, isLast, releaseBlock, retainBlock);

        LlvmApi.PositionBuilderAtEnd(builder, retainBlock);
        LlvmValueHandle decremented = LlvmApi.BuildSub(builder, count,
            LlvmApi.ConstInt(state.I64, 1, 0), "rc_drop_decremented");
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
            decremented, "rc_drop_store");
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, releaseBlock);
        EmitRuntimeRcRelease(state, allocationBase, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
        return false;
    }

    private static void EmitRuntimeRcRelease(
        LlvmCodegenState state,
        LlvmValueHandle allocationBase,
        LlvmBasicBlockHandle continueBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        EmitLeakCheckCount(state, -1, "rc_drop");
        LlvmValueHandle allocationSize = AllocationSiteSizeFromHeaderWord(state, LoadMemory(state, allocationBase,
            HeapLayouts.RcHeader.AllocationSizeOffsetBytes, "rc_drop_size"), "rc_drop");
        LlvmValueHandle shouldCache = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule,
            allocationSize,
            LlvmApi.ConstInt(state.I64, RuntimeRcMaxCachedBlockSizeBytes, 0),
            "rc_drop_should_cache");
        LlvmBasicBlockHandle cacheBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_drop_cache");
        LlvmBasicBlockHandle freeBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "rc_drop_free");
        LlvmApi.BuildCondBr(builder, shouldCache, cacheBlock, freeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, cacheBlock);
        // Debugging aid (compiling with ASHES_RC_POISON=1): overwrite a freed block's payload, so a
        // read after free shows. A second release shows by the count word (EmitFreedCellCheck).
        if (RcPoisonEnabled)
        {
            LlvmValueHandle payload = LlvmApi.BuildIntToPtr(builder,
                LlvmApi.BuildAdd(builder, allocationBase, LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "rc_poison_addr"),
                state.I8Ptr, "rc_poison_ptr");
            LlvmValueHandle payloadSize = LlvmApi.BuildSub(builder, allocationSize,
                LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "rc_poison_size");
            LlvmApi.BuildMemSet(builder, payload, LlvmApi.ConstInt(state.I8, 0xDD, 0), payloadSize, 1);
        }

        EmitCacheFreedBlock(state, allocationBase, allocationSize);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, freeBlock);
        (LlvmValueHandle largeBase, LlvmValueHandle largeSize) = AllocationSiteLargeMapping(state, allocationBase, allocationSize);
        EmitFreeOsMemory(state, largeBase, largeSize, "rc_drop_large");
        LlvmApi.BuildBr(builder, continueBlock);
    }

    // Links a freed block into its free list through its count word; a quarantined block keeps a
    // count of 0 instead and is never handed out again.
    private static void EmitCacheFreedBlock(LlvmCodegenState state, LlvmValueHandle allocationBase, LlvmValueHandle allocationSize)
    {
        if (RcQuarantineEnabled)
        {
            StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
                LlvmApi.ConstInt(state.I64, 0, 0), "rc_drop_quarantined");
            return;
        }

        LlvmValueHandle freeListSlot = EmitRuntimeRcFreeListBinSlot(
            state, allocationSize, "rc_drop");
        LlvmValueHandle freeListHead = LlvmApi.BuildLoad2(state.Target.Builder, state.I64,
            freeListSlot, "rc_drop_free_list");
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
            freeListHead, "rc_drop_next");
        LlvmApi.BuildStore(state.Target.Builder, allocationBase, freeListSlot);
    }

    private static LlvmValueHandle EmitRuntimeDropReuse(LlvmCodegenState state, LlvmValueHandle valuePtr)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "drop_reuse_result_slot");
        LlvmValueHandle allocationBase = LlvmApi.BuildSub(builder, valuePtr,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "drop_reuse_base");
        LlvmValueHandle count = EmitLoadOwnedReferenceCount(state, allocationBase, "drop_reuse_count");
        // An immortal value (see RuntimeRcImmortalSentinel/EmitHeapStringLiteral) is never unique
        // (there is no real allocation to reuse) and dropping it must not touch its header.
        LlvmValueHandle isImmortal = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count,
            LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), "drop_reuse_immortal");
        LlvmValueHandle isUnique = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count,
            LlvmApi.ConstInt(state.I64, 1, 0), "drop_reuse_unique");
        LlvmBasicBlockHandle checkUniqueBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "drop_reuse_check_unique");
        LlvmBasicBlockHandle immortalBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "drop_reuse_immortal_block");
        LlvmBasicBlockHandle uniqueBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "drop_reuse_take");
        LlvmBasicBlockHandle sharedBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "drop_reuse_shared");
        LlvmBasicBlockHandle continueBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "drop_reuse_continue");
        LlvmApi.BuildCondBr(builder, isImmortal, immortalBlock, checkUniqueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, immortalBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, checkUniqueBlock);
        EmitFreedCellCheck(state, count, "drop_reuse");
        LlvmApi.BuildCondBr(builder, isUnique, uniqueBlock, sharedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, uniqueBlock);
        LlvmApi.BuildStore(builder, valuePtr, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, sharedBlock);
        LlvmValueHandle decremented = LlvmApi.BuildSub(builder, count,
            LlvmApi.ConstInt(state.I64, 1, 0), "drop_reuse_decremented");
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
            decremented, "drop_reuse_store");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "drop_reuse_result");
    }

    private static LlvmValueHandle EmitStackAllocAdt(LlvmCodegenState state, int tag, int fieldCount, bool tagless = false)
    {
        LlvmValueHandle ptr = EmitStackAlloc(state, HeapLayouts.AdtLayout(tagless).AllocationSizeBytes(fieldCount), $"adt_stack_{tag}");
        StoreAdtTag(state, ptr, tag, tagless, $"adt_stack_tag_{tag}");
        return ptr;
    }

    /// <summary>
    /// In-place reuse: overwrites the dead cell at <paramref name="tokenPtr"/> with the new
    /// constructor tag and returns it as the new ADT, with no bump allocation. The token is a
    /// uniquely-owned cell of the same size that was just deconstructed; its fields are rewritten by
    /// the following StoreMemOffset/SetAdtField. See <see cref="IrInst.AllocReusing"/>.
    /// </summary>
    private static LlvmValueHandle EmitAllocReusing(
        LlvmCodegenState state,
        LlvmValueHandle tokenPtr,
        int tag,
        int fieldCount,
        bool runtimeManaged,
        bool listCell,
        bool tagless = false)
    {
        return runtimeManaged
            ? EmitRuntimeAllocReusing(state, tokenPtr, tag, fieldCount, listCell, tagless)
            : EmitArenaAllocReusing(state, tokenPtr, tag, fieldCount, listCell, tagless);
    }

    // An arena token is a cell lowering proved dead and unshared, but a value it could not see (a
    // parameter, a call result) may turn out reference-counted, and another owner may still hold
    // it: such a cell is left alone and a fresh cell is allocated in its place. The fresh cell goes
    // to the persistent region: the scope around a reuse result may reset the arena under it, since
    // a reused cell sits below that scope's watermark, and the new cell's borrowed children rule
    // out the reference-counted heap.
    private static LlvmValueHandle EmitArenaAllocReusing(
        LlvmCodegenState state,
        LlvmValueHandle tokenPtr,
        int tag,
        int fieldCount,
        bool listCell,
        bool tagless)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "arena_reuse_result_slot");
        LlvmValueHandle referenceCounted = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            EmitIsReferenceCounted(state, tokenPtr, "arena_reuse_token_rc"),
            LlvmApi.ConstInt(state.I64, 0, 0), "arena_reuse_token_is_rc");
        LlvmBasicBlockHandle reuseBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "arena_reuse_take");
        LlvmBasicBlockHandle freshBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "arena_reuse_fresh");
        LlvmBasicBlockHandle continueBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "arena_reuse_continue");
        LlvmApi.BuildCondBr(builder, referenceCounted, freshBlock, reuseBlock);

        LlvmApi.PositionBuilderAtEnd(builder, reuseBlock);
        if (!listCell)
        {
            StoreAdtTag(state, tokenPtr, tag, tagless, $"adt_reuse_tag_{tag}");
        }
        LlvmApi.BuildStore(builder, tokenPtr, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, freshBlock);
        LlvmValueHandle fresh = listCell
            ? EmitAllocAdtToSpace(state, 0, 2, tagless: true)
            : EmitAllocAdtToSpace(state, tag, fieldCount, tagless);
        LlvmApi.BuildStore(builder, fresh, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "arena_reuse_result");
    }

    private static LlvmValueHandle EmitRuntimeAllocReusing(
        LlvmCodegenState state,
        LlvmValueHandle tokenPtr,
        int tag,
        int fieldCount,
        bool listCell,
        bool tagless)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "alloc_reuse_result_slot");
        LlvmValueHandle hasToken = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, tokenPtr,
            LlvmApi.ConstInt(state.I64, 0, 0), "alloc_reuse_has_token");
        LlvmBasicBlockHandle reuseBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "alloc_reuse_take");
        LlvmBasicBlockHandle freshBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "alloc_reuse_fresh");
        LlvmBasicBlockHandle continueBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "alloc_reuse_continue");
        LlvmApi.BuildCondBr(builder, hasToken, reuseBlock, freshBlock);

        LlvmApi.PositionBuilderAtEnd(builder, reuseBlock);
        if (!listCell)
        {
            StoreAdtTag(state, tokenPtr, tag, tagless, $"adt_reuse_tag_{tag}");
        }
        LlvmApi.BuildStore(builder, tokenPtr, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, freshBlock);
        LlvmValueHandle fresh = listCell
            ? EmitRuntimeRcAlloc(state, HeapLayouts.List.FixedAllocationSizeBytes, "rc_list_reuse")
            : EmitAllocAdt(state, tag, fieldCount, runtimeManaged: true, tagless: tagless);
        LlvmApi.BuildStore(builder, fresh, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "alloc_reuse_result");
    }

    private static int GetAdtTagOffsetBytes()
        => HeapLayouts.Adt.TagOffsetBytes
            ?? throw new InvalidOperationException("The ADT heap layout must contain a constructor tag.");

    private static bool StoreAdtField(LlvmCodegenState state, LlvmValueHandle adtPtr, int fieldIndex, LlvmValueHandle value, string name, bool tagless = false)
        => StoreMemory(state, adtPtr, HeapLayouts.AdtLayout(tagless).PayloadWordOffsetBytes(fieldIndex), value, name);

    private static LlvmValueHandle LoadAdtTag(LlvmCodegenState state, LlvmValueHandle adtPtr, string name)
        => LoadMemory(state, adtPtr, GetAdtTagOffsetBytes(), name);

    private static LlvmValueHandle LoadAdtField(LlvmCodegenState state, LlvmValueHandle adtPtr, int fieldIndex, string name, bool tagless = false)
        => LoadMemory(state, adtPtr, HeapLayouts.AdtLayout(tagless).PayloadWordOffsetBytes(fieldIndex), name);

    private static bool StoreListHead(LlvmCodegenState state, LlvmValueHandle listPtr, LlvmValueHandle value, string name)
        => StoreMemory(state, listPtr, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex), value, name);

    private static bool StoreListTail(LlvmCodegenState state, LlvmValueHandle listPtr, LlvmValueHandle value, string name)
        => StoreMemory(state, listPtr, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex), value, name);

    private static LlvmValueHandle LoadListHead(LlvmCodegenState state, LlvmValueHandle listPtr, string name)
        => LoadMemory(state, listPtr, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex), name);

    private static LlvmValueHandle LoadListTail(LlvmCodegenState state, LlvmValueHandle listPtr, string name)
        => LoadMemory(state, listPtr, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex), name);

    private static bool StoreMemory(LlvmCodegenState state, LlvmValueHandle baseAddress, int offsetBytes, LlvmValueHandle value, string name)
    {
        LlvmValueHandle ptr = GetMemoryPointer(state, baseAddress, offsetBytes, name + "_ptr");
        LlvmApi.BuildStore(state.Target.Builder, NormalizeToI64(state, value), ptr);
        return false;
    }

    private static LlvmValueHandle LoadMemory(LlvmCodegenState state, LlvmValueHandle baseAddress, int offsetBytes, string name)
    {
        LlvmValueHandle ptr = GetMemoryPointer(state, baseAddress, offsetBytes, name + "_ptr");
        return LlvmApi.BuildLoad2(state.Target.Builder, state.I64, ptr, name);
    }

    private static LlvmValueHandle GetMemoryPointer(LlvmCodegenState state, LlvmValueHandle baseAddress, int offsetBytes, string name)
    {
        LlvmValueHandle basePtr = LlvmApi.BuildIntToPtr(state.Target.Builder, baseAddress, state.I8Ptr, name + "_base");
        LlvmValueHandle bytePtr = LlvmApi.BuildGEP2(state.Target.Builder,
            state.I8,
            basePtr,
            [
                LlvmApi.ConstInt(state.I64, (ulong)offsetBytes, 0)
            ],
            name + "_byte");
        return LlvmApi.BuildBitCast(state.Target.Builder, bytePtr, state.I64Ptr, name);
    }

    private static LlvmValueHandle EmitStringComparison(LlvmCodegenState state, LlvmValueHandle leftRef, LlvmValueHandle rightRef)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "str_cmp_result");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), resultSlot);

        LlvmValueHandle leftLen = LoadStringLength(state, leftRef, "str_cmp_left_len");
        LlvmValueHandle rightLen = LoadStringLength(state, rightRef, "str_cmp_right_len");
        LlvmValueHandle leftBytes = GetStringBytesPointer(state, leftRef, "str_cmp_left_bytes");
        LlvmValueHandle rightBytes = GetStringBytesPointer(state, rightRef, "str_cmp_right_bytes");

        var lenEqBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "str_cmp_len_eq");
        var notEqBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "str_cmp_not_eq");
        var eqBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "str_cmp_eq");
        var continueBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "str_cmp_continue");

        // If lengths differ → not equal
        LlvmValueHandle lenEq = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, leftLen, rightLen, "str_cmp_len_match");
        LlvmApi.BuildCondBr(builder, lenEq, lenEqBlock, notEqBlock);

        LlvmApi.PositionBuilderAtEnd(builder, notEqBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        // Lengths equal → call memcmp to compare byte data
        LlvmApi.PositionBuilderAtEnd(builder, lenEqBlock);
        LlvmTypeHandle i32 = LlvmApi.Int32TypeInContext(state.Target.Context);
        LlvmTypeHandle memcmpType = LlvmApi.FunctionType(i32, [state.I8Ptr, state.I8Ptr, state.I64]);
        LlvmValueHandle memcmpFn = LlvmApi.GetNamedFunction(state.Target.Module, "memcmp");
        LlvmValueHandle cmpResult = LlvmApi.BuildCall2(builder, memcmpType, memcmpFn,
            [leftBytes, rightBytes, leftLen], "str_cmp_memcmp");
        LlvmValueHandle isZero = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, cmpResult, LlvmApi.ConstInt(i32, 0, 0), "str_cmp_is_eq");
        LlvmApi.BuildCondBr(builder, isZero, eqBlock, notEqBlock);

        LlvmApi.PositionBuilderAtEnd(builder, eqBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 1, 0), resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "str_cmp_result_value");
    }

    private static LlvmValueHandle EmitStringConcat(
        LlvmCodegenState state,
        LlvmValueHandle leftRef,
        LlvmValueHandle rightRef,
        bool runtimeManaged = false)
    {
        LlvmValueHandle helper = GetOrEmitStringConcatHelper(state, runtimeManaged);
        LlvmTypeHandle helperType = StringConcatHelperType(state, runtimeManaged);
        LlvmValueHandle[] arguments = runtimeManaged
            ? [leftRef, rightRef, state.RcFreeListSlot, state.RcArenaCursorSlot, state.RcArenaEndSlot]
            : [leftRef, rightRef, state.HeapCursorSlot, state.HeapEndSlot];
        return EmitSiteAttributedCall(state, () => LlvmApi.BuildCall2(
            state.Target.Builder,
            helperType,
            helper,
            arguments,
            runtimeManaged ? "rc_str_cat_result" : "str_cat_result"));
    }

    private const string ArenaStringConcatHelperName = "__ashes_string_concat_arena";
    private const string RuntimeRcStringConcatHelperName = "__ashes_string_concat_rc";

    private static LlvmTypeHandle StringConcatHelperType(LlvmCodegenState state, bool runtimeManaged) =>
        runtimeManaged
            ? LlvmApi.FunctionType(state.I64, [state.I64, state.I64, state.I64Ptr, state.I64Ptr, state.I64Ptr])
            : LlvmApi.FunctionType(state.I64, [state.I64, state.I64, state.I64Ptr, state.I64Ptr]);

    private static LlvmValueHandle GetOrEmitStringConcatHelper(LlvmCodegenState state, bool runtimeManaged)
    {
        // Concatenation is common in compiler-shaped programs, and its allocation/view-aware copy
        // path is large. Keep one module-level body per allocation policy instead of making LLVM
        // lower thousands of identical copies. The allocator slots are explicit parameters because
        // lifted functions and parallel workers can use different thread-local arenas.
        string helperName = runtimeManaged ? RuntimeRcStringConcatHelperName : ArenaStringConcatHelperName;
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, helperName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle fn = LlvmApi.AddFunction(state.Target.Module, helperName, StringConcatHelperType(state, runtimeManaged));
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("nounwind"), 0));

        LlvmBasicBlockHandle entryBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry");
        LlvmApi.PositionBuilderAtEnd(builder, entryBlock);

        LlvmCodegenState helperState = state with
        {
            Function = fn,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            HeapCursorSlot = runtimeManaged ? state.HeapCursorSlot : LlvmApi.GetParam(fn, 2),
            HeapEndSlot = runtimeManaged ? state.HeapEndSlot : LlvmApi.GetParam(fn, 3),
            RcFreeListSlot = runtimeManaged ? LlvmApi.GetParam(fn, 2) : state.RcFreeListSlot,
            RcArenaCursorSlot = runtimeManaged ? LlvmApi.GetParam(fn, 3) : state.RcArenaCursorSlot,
            RcArenaEndSlot = runtimeManaged ? LlvmApi.GetParam(fn, 4) : state.RcArenaEndSlot,
            IsEntry = false,
        };
        LlvmValueHandle result = EmitStringConcatBody(
            helperState,
            LlvmApi.GetParam(fn, 0),
            LlvmApi.GetParam(fn, 1),
            runtimeManaged);
        LlvmApi.BuildRet(builder, result);

        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        return fn;
    }

    private static LlvmValueHandle EmitStringConcatBody(
        LlvmCodegenState state,
        LlvmValueHandle leftRef,
        LlvmValueHandle rightRef,
        bool runtimeManaged)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle leftLen = LoadStringLength(state, leftRef, "str_cat_left_len");
        LlvmValueHandle rightLen = LoadStringLength(state, rightRef, "str_cat_right_len");
        LlvmValueHandle totalLen = LlvmApi.BuildAdd(builder, leftLen, rightLen, "str_cat_total_len");
        LlvmValueHandle totalBytes = LlvmApi.BuildAdd(builder, totalLen, LlvmApi.ConstInt(state.I64, 8, 0), "str_cat_total_bytes");
        LlvmValueHandle destRef = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, totalBytes, "rc_str_cat")
            : EmitArenaValueAllocDynamic(state, totalBytes);
        StoreMemory(state, destRef, 0, totalLen, "str_cat_len");

        LlvmValueHandle destBytes = GetStringBytesPointer(state, destRef, "str_cat_dest_bytes");
        LlvmValueHandle leftBytes = GetStringBytesPointer(state, leftRef, "str_cat_left_bytes");
        LlvmValueHandle rightBytes = GetStringBytesPointer(state, rightRef, "str_cat_right_bytes");
        EmitCopyBytes(state, destBytes, leftBytes, leftLen, "str_cat_copy_left");
        LlvmValueHandle rightDest = LlvmApi.BuildGEP2(builder, state.I8, destBytes, [leftLen], "str_cat_right_dest");
        EmitCopyBytes(state, rightDest, rightBytes, rightLen, "str_cat_copy_right");
        return destRef;
    }

    // N-ary string concatenation folded from a left-nested ConcatStr chain (IrOptimizer's
    // FoldConcatStrChains). Unlike the pairwise helper above, this is emitted inline per call site
    // rather than through a shared module-level function, since the part count varies per site; N is
    // small in practice (idiomatic string-building chains), so this does not meaningfully bloat code
    // size. One allocation for the sum of every part's length, then each part's bytes copied directly
    // into its final position — O(n) total bytes copied instead of the O(n^2) a left-nested chain of
    // pairwise ConcatStr calls would pay.
    private static LlvmValueHandle EmitStringConcatN(
        LlvmCodegenState state,
        IReadOnlyList<LlvmValueHandle> partRefs,
        bool runtimeManaged)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        var lengths = new LlvmValueHandle[partRefs.Count];
        LlvmValueHandle totalLen = LlvmApi.ConstInt(state.I64, 0, 0);
        for (int i = 0; i < partRefs.Count; i++)
        {
            lengths[i] = LoadStringLength(state, partRefs[i], $"str_cat_n_len_{i}");
            totalLen = LlvmApi.BuildAdd(builder, totalLen, lengths[i], $"str_cat_n_total_len_{i}");
        }
        LlvmValueHandle totalBytes = LlvmApi.BuildAdd(builder, totalLen, LlvmApi.ConstInt(state.I64, 8, 0), "str_cat_n_total_bytes");
        LlvmValueHandle destRef = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, totalBytes, "rc_str_cat_n")
            : EmitArenaValueAllocDynamic(state, totalBytes);
        StoreMemory(state, destRef, 0, totalLen, "str_cat_n_len");

        LlvmValueHandle destBytes = GetStringBytesPointer(state, destRef, "str_cat_n_dest_bytes");
        LlvmValueHandle offset = LlvmApi.ConstInt(state.I64, 0, 0);
        for (int i = 0; i < partRefs.Count; i++)
        {
            LlvmValueHandle partBytes = GetStringBytesPointer(state, partRefs[i], $"str_cat_n_part_bytes_{i}");
            LlvmValueHandle destAt = LlvmApi.BuildGEP2(builder, state.I8, destBytes, [offset], $"str_cat_n_dest_at_{i}");
            EmitCopyBytes(state, destAt, partBytes, lengths[i], $"str_cat_n_copy_{i}");
            offset = LlvmApi.BuildAdd(builder, offset, lengths[i], $"str_cat_n_offset_{i}");
        }
        return destRef;
    }

    private static void EmitCopyBytes(LlvmCodegenState state, LlvmValueHandle destBytes, LlvmValueHandle sourceBytes, LlvmValueHandle length, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // Use llvm.memcpy intrinsic — LLVM will lower this to vectorized
        // copies (rep movsb / movaps) instead of a byte-by-byte loop.
        LlvmApi.BuildMemCpy(builder, destBytes, 1, sourceBytes, 1, length);
    }

    /// <summary>
    /// Overlap-safe byte copy for the arena copy-out paths. After RestoreArenaState the
    /// destination is allocated from the reset cursor at or below the still-readable source
    /// (dest &lt;= src), so the ranges may overlap when the scope allocated less than the copied
    /// size before the source object. That layout is safe for a forward copy but is undefined
    /// for llvm.memcpy — at -O2 LLVM vectorizes/reorders the copy and corrupts the overlapping
    /// tail (observed as record fields taking neighboring fields' values). llvm.memmove is no
    /// alternative: it lowers to a memmove libcall and Ashes executables link no libc. The copy
    /// is emitted as a call to a shared helper whose body is an ascending byte loop (each byte
    /// is read before any later write can reach it precisely because dest &lt;= src); the helper
    /// carries noinline + no-builtins so LLVM's loop-idiom pass cannot rewrite the loop back
    /// into a memcpy/memmove libcall.
    /// </summary>
    private static void EmitMoveBytes(LlvmCodegenState state, LlvmValueHandle destBytes, LlvmValueHandle sourceBytes, LlvmValueHandle length, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle helper = GetOrEmitMoveBytesHelper(state);
        LlvmTypeHandle helperType = MoveBytesHelperType(state);
        LlvmApi.BuildCall2(builder, helperType, helper, [destBytes, sourceBytes, length], "");
    }

    private const string MoveBytesHelperName = "__ashes_move_bytes";

    private static LlvmTypeHandle MoveBytesHelperType(LlvmCodegenState state) =>
        LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I8Ptr, state.I8Ptr, state.I64]);

    private static LlvmValueHandle GetOrEmitMoveBytesHelper(LlvmCodegenState state)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, MoveBytesHelperName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);

        LlvmValueHandle fn = LlvmApi.AddFunction(state.Target.Module, MoveBytesHelperName, MoveBytesHelperType(state));
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("nounwind"), 0));
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateStringAttribute(state.Target.Context, "no-builtins", ""));

        LlvmValueHandle destParam = LlvmApi.GetParam(fn, 0);
        LlvmValueHandle srcParam = LlvmApi.GetParam(fn, 1);
        LlvmValueHandle lenParam = LlvmApi.GetParam(fn, 2);

        var entryBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry");
        var headBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "move_head");
        var bodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "move_body");
        var exitBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "move_exit");

        LlvmApi.PositionBuilderAtEnd(builder, entryBlock);
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, "move_idx");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmApi.BuildBr(builder, headBlock);

        LlvmApi.PositionBuilderAtEnd(builder, headBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, "move_i");
        LlvmValueHandle hasMore = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, index, lenParam, "move_more");
        LlvmApi.BuildCondBr(builder, hasMore, bodyBlock, exitBlock);

        LlvmApi.PositionBuilderAtEnd(builder, bodyBlock);
        LlvmValueHandle srcPtr = LlvmApi.BuildGEP2(builder, state.I8, srcParam, [index], "move_src");
        LlvmValueHandle destPtr = LlvmApi.BuildGEP2(builder, state.I8, destParam, [index], "move_dest");
        LlvmApi.BuildStore(builder, LlvmApi.BuildLoad2(builder, state.I8, srcPtr, "move_byte"), destPtr);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, 1, 0), "move_next"), indexSlot);
        LlvmApi.BuildBr(builder, headBlock);

        LlvmApi.PositionBuilderAtEnd(builder, exitBlock);
        LlvmApi.BuildRetVoid(builder);

        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        return fn;
    }

    // String header word: bits [0..62] = byte length, bit 63 = "view" flag. An owned string is
    // {len, inline bytes…}; a view is {len|VIEW, backing-bytes-pointer} pointing into another
    // string's bytes (no copy), used by uncons/substring. Views are materialized to owned strings by
    // the copy-out / deep-copy paths, so a value that crosses an arena reset is never a dangling view.
    private const ulong StringViewFlag = 1UL << 63;

    private static LlvmValueHandle LoadStringLength(LlvmCodegenState state, LlvmValueHandle stringRef, string name)
    {
        LlvmValueHandle raw = EmitCheckedRegionLoad(state, LoadMemory(state, stringRef, 0, name + "_raw"), name + "_raw");
        return LlvmApi.BuildAnd(state.Target.Builder, raw, LlvmApi.ConstInt(state.I64, ~StringViewFlag, 0), name);
    }

    private static LlvmValueHandle GetStringBytesPointer(LlvmCodegenState state, LlvmValueHandle stringRef, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // Branchless: owned → bytes inline at ref+8; view → backing pointer stored at ref+8.
        LlvmValueHandle raw = LoadMemory(state, stringRef, 0, name + "_hdr");
        LlvmValueHandle isView = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            LlvmApi.BuildAnd(builder, raw, LlvmApi.ConstInt(state.I64, StringViewFlag, 0), name + "_view_bit"),
            LlvmApi.ConstInt(state.I64, 0, 0), name + "_is_view");
        LlvmValueHandle inlineAddr = LlvmApi.BuildAdd(builder, stringRef, LlvmApi.ConstInt(state.I64, 8, 0), name + "_inline_addr");
        LlvmValueHandle viewPtr = LoadMemory(state, stringRef, 8, name + "_view_ptr");
        LlvmValueHandle byteAddress = LlvmApi.BuildSelect(builder, isView, viewPtr, inlineAddr, name + "_addr");
        return LlvmApi.BuildIntToPtr(builder, byteAddress, state.I8Ptr, name);
    }

    // Builds a view string {len|VIEW, backingBytesPtr} — O(1), no byte copy. The backing must outlive
    // the view (the copy-out/deep-copy paths materialize views before a value crosses an arena reset).
    private static LlvmValueHandle EmitStringView(LlvmCodegenState state, LlvmValueHandle bytesPtr, LlvmValueHandle len, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle normalizedLen = NormalizeToI64(state, len);
        LlvmValueHandle viewRef = EmitArenaValueAlloc(state, 16);
        LlvmValueHandle tagged = LlvmApi.BuildOr(builder, normalizedLen, LlvmApi.ConstInt(state.I64, StringViewFlag, 0), prefix + "_tagged_len");
        StoreMemory(state, viewRef, 0, tagged, prefix + "_len");
        LlvmValueHandle bytesAsInt = LlvmApi.BuildPtrToInt(builder, bytesPtr, state.I64, prefix + "_bytes_int");
        StoreMemory(state, viewRef, 8, bytesAsInt, prefix + "_ptr");
        return viewRef;
    }

    private static LlvmValueHandle EmitImmortalStringView(LlvmCodegenState state, LlvmValueHandle bytesAddress, LlvmValueHandle len, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle viewRef = EmitImmortalRegionCell(state, 16, prefix);
        LlvmValueHandle tagged = LlvmApi.BuildOr(builder, NormalizeToI64(state, len), LlvmApi.ConstInt(state.I64, StringViewFlag, 0), prefix + "_tagged_len");
        StoreMemory(state, viewRef, 0, tagged, prefix + "_len");
        StoreMemory(state, viewRef, 8, bytesAddress, prefix + "_ptr");
        return viewRef;
    }

    private static LlvmValueHandle EmitAllocDynamic(LlvmCodegenState state, LlvmValueHandle sizeBytes)
        => EmitAllocDynamic(state, sizeBytes, state.HeapCursorSlot, state.HeapEndSlot);

    private static LlvmValueHandle EmitAllocDynamic(LlvmCodegenState state, LlvmValueHandle sizeBytes, LlvmValueHandle cursorSlot, LlvmValueHandle endSlot)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle normalizedSize = AlignRuntimeSize(state, sizeBytes, "heap_alloc_size");
        EmitHeapEnsureSpace(state, normalizedSize, cursorSlot, endSlot);
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, cursorSlot, "heap_cursor_value_dyn");
        LlvmValueHandle nextCursor = LlvmApi.BuildAdd(builder, cursor, normalizedSize, "heap_cursor_next_dyn");
        LlvmApi.BuildStore(builder, nextCursor, cursorSlot);
        return cursor;
    }

    /// <summary>
    /// Arena-allocates a <c>Str</c>/<c>Bytes</c>/<c>BigInt</c> value behind an immortal RC header.
    /// Every such value the program can hold must be safe to hand to <see cref="EmitRuntimeRcDup"/>,
    /// <see cref="EmitRuntimeRcDrop"/>, and <see cref="EmitRuntimeDropReuse"/>: lowering retains and
    /// releases a string it extracts from a pattern regardless of whether the structure it came from is
    /// runtime-managed (see <c>ResolvePatternBindingPlacementOutcome</c>), and static literals already
    /// carry this header for the same reason (<see cref="EmitHeapStringLiteral"/>). A bare
    /// <c>{len, bytes}</c> arena string has whatever preceded it where a count word is expected, so an RC
    /// operation on it corrupts its neighbor. The header marks the value immortal: retains and releases
    /// are no-ops, uniqueness reads as false, and the arena reset that owns the value frees it as before.
    /// The value pointer is the word after the header, exactly as for a runtime-managed allocation.
    /// </summary>
    private static LlvmValueHandle EmitArenaValueAllocDynamic(LlvmCodegenState state, LlvmValueHandle valueSizeBytes)
        => EmitArenaValueAllocDynamic(state, valueSizeBytes, state.HeapCursorSlot, state.HeapEndSlot);

    private static LlvmValueHandle EmitArenaValueAllocDynamic(
        LlvmCodegenState state,
        LlvmValueHandle valueSizeBytes,
        LlvmValueHandle cursorSlot,
        LlvmValueHandle endSlot)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle totalSize = LlvmApi.BuildAdd(
            builder,
            NormalizeToI64(state, valueSizeBytes),
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0),
            "arena_value_total_size");
        LlvmValueHandle allocationBase = EmitAllocDynamic(state, totalSize, cursorSlot, endSlot);
        return EmitArenaValueHeader(state, allocationBase);
    }

    private static LlvmValueHandle EmitArenaValueAlloc(LlvmCodegenState state, int valueSizeBytes)
    {
        LlvmValueHandle allocationBase = EmitAlloc(state, HeapLayouts.RcHeader.TotalAllocationSizeBytes(valueSizeBytes));
        return EmitArenaValueHeader(state, allocationBase);
    }

    private static LlvmValueHandle EmitArenaValueHeader(LlvmCodegenState state, LlvmValueHandle allocationBase)
    {
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes,
            LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), "arena_value_immortal_count");
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.AllocationSizeOffsetBytes,
            LlvmApi.ConstInt(state.I64, 0, 0), "arena_value_unused_size");
        return LlvmApi.BuildAdd(state.Target.Builder, allocationBase,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "arena_value");
    }

    private static LlvmValueHandle AlignRuntimeSize(LlvmCodegenState state, LlvmValueHandle sizeBytes, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle normalizedSize = NormalizeToI64(state, sizeBytes);
        LlvmValueHandle plusSeven = LlvmApi.BuildAdd(builder, normalizedSize, LlvmApi.ConstInt(state.I64, 7, 0), name + "_plus_7");
        return LlvmApi.BuildAnd(builder, plusSeven, LlvmApi.ConstInt(state.I64, 0xFFFFFFFFFFFFFFF8UL, 0), name + "_aligned");
    }

    /// <summary>
    /// Allocates the initial heap chunk at program entry via mmap (Linux) or VirtualAlloc (Windows).
    /// Sets __ashes_heap_cursor and __ashes_heap_end globals.
    /// The first 8 bytes of each chunk store the base address of the previous chunk (0 for the
    /// first chunk). This linked-list header enables RestoreArenaState to walk back and reclaim
    /// OS chunks that are no longer reachable after an arena reset.
    /// </summary>
    /// <summary>
    /// Points the GS segment base at the main thread's control block (TCB) and writes the
    /// TCB self-pointer at offset 0, then returns the TCB base as an i64. Emitted once in the
    /// entry prologue on linux-x64. GS (not FS) is used because the dynamically linked glibc
    /// runtime owns the FS base for its own thread-local storage; GS is free for application
    /// use on x86-64 Linux. The TCB is a zero-initialised BSS global (can't fail, no syscall
    /// to allocate it); worker threads instead get a freshly mmap'd TCB at spawn time.
    /// Lifted functions recover this same base via <see cref="EmitReadTcbBaseFromGs"/>.
    /// </summary>
    private static LlvmValueHandle EmitMainThreadTlsInit(LlvmCodegenState state)
    {
        LlvmTypeHandle tcbType = LlvmApi.ArrayType2(state.I8, (ulong)MainTcbSizeBytes);
        LlvmValueHandle tcb = LlvmApi.AddGlobal(state.Target.Module, tcbType, "__ashes_main_tcb");
        LlvmApi.SetLinkage(tcb, LlvmLinkage.Internal);
        LlvmApi.SetInitializer(tcb, LlvmApi.ConstNull(tcbType));
        LlvmValueHandle tcbAddr = LlvmApi.BuildPtrToInt(state.Target.Builder, tcb, state.I64, "main_tcb_addr");
        // Point GS base at the TCB.
        EmitLinuxSyscall(state, SyscallArchPrctl,
            LlvmApi.ConstInt(state.I64, (ulong)ArchSetGs, 0),
            tcbAddr,
            LlvmApi.ConstInt(state.I64, 0, 0),
            "arch_set_gs");
        // Store the TCB self-pointer at offset 0 so lifted functions can recover the base
        // through `movq %gs:0` (see EmitReadTcbBaseFromGs).
        StoreMemory(state, tcbAddr, (int)TcbSelfOffset, tcbAddr, "tcb_self_ptr");
        return tcbAddr;
    }

    /// <summary>
    /// Reads the current thread's TCB base from the GS self-pointer using a single opaque
    /// inline-asm <c>movq %gs:0, $0</c>. Going through inline asm (rather than an
    /// address-space-256 pointer) keeps the loaded value free of segment provenance, which
    /// the O0 FastISel path otherwise mis-propagates into subsequent ordinary stores.
    /// </summary>
    private static LlvmValueHandle EmitReadTcbBaseFromGs(LlvmCodegenState state)
    {
        LlvmTypeHandle readType = LlvmApi.FunctionType(state.I64, []);
        // The read is removable when unused, but it observes implicit memory outside the LLVM
        // operand list. The memory clobber prevents motion across TCB initialization or a thread-
        // pointer change while still allowing LLVM to CSE reads where the memory state is stable.
        LlvmValueHandle read = LlvmApi.GetInlineAsm(readType, "movq %gs:0, $0", "=r,~{memory}", false, false);
        return LlvmApi.BuildCall2(state.Target.Builder, readType, read, [], "tcb_base");
    }

    // Windows per-thread arena: the TCB base pointer lives in the TEB's ArbitraryUserPointer field
    // (TEB+0x28), a slot Windows never uses and that is genuinely per-thread. This mirrors the linux
    // GS:0 self-pointer approach — no TlsAlloc, no collision with a loaded runtime's TLS indices, and
    // a cheap inline read that LLVM can hoist/CSE. The TEB is reached via the GS segment on win-x64
    // and via the reserved x18 register on win-arm64 (Windows-on-ARM dedicates x18 to the TEB base).
    private const int WindowsTebArenaSlotOffset = 0x28;

    private static LlvmValueHandle EmitReadTcbBaseFromTeb(LlvmCodegenState state)
    {
        LlvmTypeHandle readType = LlvmApi.FunctionType(state.I64, []);
        string asm = IsArm64Flavor(state.Flavor)
            ? $"ldr $0, [x18, #{WindowsTebArenaSlotOffset}]"
            : $"movq %gs:{WindowsTebArenaSlotOffset}, $0";
        LlvmValueHandle read = LlvmApi.GetInlineAsm(readType, asm, "=r,~{memory}", false, false);
        return LlvmApi.BuildCall2(state.Target.Builder, readType, read, [], "teb_tcb_base");
    }

    private static void EmitWriteTcbBaseToTeb(LlvmCodegenState state, LlvmValueHandle tcbAddr)
    {
        LlvmTypeHandle writeType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64]);
        string asm = IsArm64Flavor(state.Flavor)
            ? $"str $0, [x18, #{WindowsTebArenaSlotOffset}]"
            : $"movq $0, %gs:{WindowsTebArenaSlotOffset}";
        LlvmValueHandle write = LlvmApi.GetInlineAsm(writeType, asm, "r,~{memory}", true, false);
        LlvmApi.BuildCall2(state.Target.Builder, writeType, write, [tcbAddr], "");
    }

    // arm64 main-thread arena setup, safe for both static and dynamic executables. The per-thread
    // arena cursors are local-exec TLS (TPREL = 16-byte TCB reserve + their block offset). Who owns
    // TPIDR_EL0 differs by link kind:
    //   * Static executable (pure compute / parallelism): no loader runs, so the kernel leaves
    //     TPIDR_EL0 zero. We point it at a zeroed BSS block that backs the arena — MainTcbSizeBytes
    //     (512) easily covers the 16-byte reserve + the six i64 cursors.
    //   * Dynamic executable (networking's libc imports; user externals): the loader already set up
    //     TPIDR_EL0 and the static-TLS block (reserving this image's PT_TLS at the same TPREL the
    //     linker baked in), and its DTV backs libc's dynamic TLS. We must NOT clobber
    //     it — doing so breaks libc thread-local access.
    // Rather than predict the link kind at codegen time, branch on TPIDR_EL0 at runtime: a loader
    // always leaves it non-zero, an unloaded static image leaves it zero. This makes the same entry
    // prologue correct for both, so networking (dynamic) and parallelism (which needs the TLS arena
    // to give each `both` worker its own arena) coexist on arm64.
    private static void EmitArm64MainThreadTlsSetup(LlvmCodegenState state)
    {
        LlvmTypeHandle blockType = LlvmApi.ArrayType2(state.I8, (ulong)MainTcbSizeBytes);
        LlvmValueHandle block = state.Target.GetOrAddNamedGlobal("__ashes_arm64_tls_block", () =>
        {
            LlvmValueHandle g = LlvmApi.AddGlobal(state.Target.Module, blockType, "__ashes_arm64_tls_block");
            LlvmApi.SetInitializer(g, LlvmApi.ConstNull(blockType));
            LlvmApi.SetLinkage(g, LlvmLinkage.Internal);
            return g;
        });
        LlvmValueHandle blockAddr = LlvmApi.BuildPtrToInt(state.Target.Builder, block, state.I64, "arm64_tls_block_addr");
        // if (TPIDR_EL0 == 0) TPIDR_EL0 = blockAddr;  — keep a loader-provided thread pointer intact.
        LlvmTypeHandle fnType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64]);
        LlvmValueHandle asm = LlvmApi.GetInlineAsm(fnType,
            "mrs x9, tpidr_el0\n\tcbnz x9, 1f\n\tmsr tpidr_el0, $0\n\t1:",
            "r,~{x9},~{memory}", true, false);
        LlvmApi.BuildCall2(state.Target.Builder, fnType, asm, [blockAddr], "");
    }

    // Sets TPIDR_EL0 (the aarch64 thread pointer) to the given block address. Used by the main entry
    // (static executable) and by each parallel worker to point its thread-local arena at its own block.
    private static void EmitArm64SetThreadPointer(LlvmCodegenState state, LlvmValueHandle blockAddr)
    {
        LlvmTypeHandle fnType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64]);
        LlvmValueHandle asm = LlvmApi.GetInlineAsm(fnType, "msr tpidr_el0, $0", "r,~{memory}", true, false);
        LlvmApi.BuildCall2(state.Target.Builder, fnType, asm, [blockAddr], "");
    }

    // Repoints a bare runtime state's allocator slots at the arm64 thread-local globals, so
    // reads/writes go through TP+tprel (this thread's TLS block). Used by the parallel worker after it
    // sets TPIDR_EL0 to its own block.
    private static LlvmCodegenState WithArm64ThreadLocalArenaSlots(LlvmCodegenState state) => state with
    {
        HeapCursorSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_heap_cursor"),
        HeapEndSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_heap_end"),
        ToSpaceCursorSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_tospace_cursor"),
        ToSpaceEndSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_tospace_end"),
        BlobCursorSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_blob_cursor"),
        BlobEndSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_blob_end"),
        RcFreeListSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_rc_free_list"),
        RcArenaCursorSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_rc_arena_cursor"),
        RcArenaEndSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_rc_arena_end"),
    };

    // win-x64 analog of EmitMainThreadTlsInit: publish the main-thread TCB pointer into TEB+0x28.
    // No arch_prctl — GS already addresses the OS-provided TEB on Windows x64.
    private static LlvmValueHandle EmitMainThreadTlsInitWindows(LlvmCodegenState state)
    {
        LlvmTypeHandle tcbType = LlvmApi.ArrayType2(state.I8, (ulong)MainTcbSizeBytes);
        LlvmValueHandle tcb = LlvmApi.AddGlobal(state.Target.Module, tcbType, "__ashes_main_tcb");
        LlvmApi.SetLinkage(tcb, LlvmLinkage.Internal);
        LlvmApi.SetInitializer(tcb, LlvmApi.ConstNull(tcbType));
        LlvmValueHandle tcbAddr = LlvmApi.BuildPtrToInt(state.Target.Builder, tcb, state.I64, "win_main_tcb_addr");
        StoreMemory(state, tcbAddr, (int)TcbSelfOffset, tcbAddr, "win_tcb_self_ptr");
        EmitWriteTcbBaseToTeb(state, tcbAddr);
        return tcbAddr;
    }

    /// <summary>
    /// Returns <paramref name="state"/> with its arena cursor/end slots repointed at the
    /// current thread's TCB on linux-x64; a no-op on other flavors (which keep module-global
    /// arena slots). Intended for non-entry functions (runtime ABI helpers, lifted closures):
    /// the builder must be positioned in the function's entry block before any allocation.
    /// </summary>
    private static LlvmCodegenState WithLinuxThreadArena(LlvmCodegenState state)
    {
        LlvmValueHandle tcbBase;
        if (state.Flavor == LlvmCodegenFlavor.LinuxX64)
        {
            tcbBase = EmitReadTcbBaseFromGs(state);
        }
        else if (IsWindowsFlavor(state.Flavor))
        {
            tcbBase = EmitReadTcbBaseFromTeb(state);
        }
        else
        {
            // arm64 has no spare thread register, so its allocator state lives in plain module
            // globals (marked thread-local at creation for the TLS arena): re-point the slots a
            // bare runtime state leaves unset at them, so the function's allocations and releases
            // name real storage instead of a default handle.
            return state with
            {
                ToSpaceCursorSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_tospace_cursor"),
                ToSpaceEndSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_tospace_end"),
                BlobCursorSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_blob_cursor"),
                BlobEndSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_blob_end"),
                RcFreeListSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_rc_free_list"),
                RcArenaCursorSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_rc_arena_cursor"),
                RcArenaEndSlot = LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_rc_arena_end"),
            };
        }

        (LlvmValueHandle cursor, LlvmValueHandle end) = BuildLinuxArenaSlots(state, tcbBase);
        LlvmValueHandle rcFreeListSlot = BuildLinuxTcbSlot(state, tcbBase, TcbRcFreeListOffset, "rc_free_list");
        (LlvmValueHandle rcArenaCursor, LlvmValueHandle rcArenaEnd) = BuildLinuxTcbSlots(
            state, tcbBase, TcbRcArenaCursorOffset, TcbRcArenaEndOffset);
        return state with
        {
            HeapCursorSlot = cursor,
            HeapEndSlot = end,
            RcFreeListSlot = rcFreeListSlot,
            RcArenaCursorSlot = rcArenaCursor,
            RcArenaEndSlot = rcArenaEnd,
        };
    }

    /// <summary>
    /// Builds this thread's arena cursor and end pointers (ordinary address-space-0 pointers)
    /// from the TCB base, at <see cref="TcbHeapCursorOffset"/> / <see cref="TcbHeapEndOffset"/>.
    /// </summary>
    private static (LlvmValueHandle Cursor, LlvmValueHandle End) BuildLinuxArenaSlots(LlvmCodegenState state, LlvmValueHandle tcbBase)
        => BuildLinuxTcbSlots(state, tcbBase, TcbHeapCursorOffset, TcbHeapEndOffset);

    /// <summary>
    /// Materializes a pair of i64 slot pointers into this thread's TCB at the given byte offsets
    /// (e.g. the main arena cursor/end, or the to-space cursor/end). Used to address per-thread arena
    /// state as ordinary pointers after the TCB base has been recovered.
    /// </summary>
    private static (LlvmValueHandle Cursor, LlvmValueHandle End) BuildLinuxTcbSlots(LlvmCodegenState state, LlvmValueHandle tcbBase, ulong cursorOffset, ulong endOffset)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle cursorAddr = LlvmApi.BuildAdd(builder, tcbBase,
            LlvmApi.ConstInt(state.I64, cursorOffset, 0), "tcb_cursor_addr");
        LlvmValueHandle endAddr = LlvmApi.BuildAdd(builder, tcbBase,
            LlvmApi.ConstInt(state.I64, endOffset, 0), "tcb_end_addr");
        return (
            LlvmApi.BuildIntToPtr(builder, cursorAddr, state.I64Ptr, "tcb_cursor_ptr"),
            LlvmApi.BuildIntToPtr(builder, endAddr, state.I64Ptr, "tcb_end_ptr"));
    }

    private static LlvmValueHandle BuildLinuxTcbSlot(
        LlvmCodegenState state,
        LlvmValueHandle tcbBase,
        ulong offset,
        string name)
    {
        LlvmValueHandle address = LlvmApi.BuildAdd(state.Target.Builder, tcbBase,
            LlvmApi.ConstInt(state.I64, offset, 0), name + "_addr");
        return LlvmApi.BuildIntToPtr(state.Target.Builder, address, state.I64Ptr, name + "_ptr");
    }

    // Each OS chunk carries an 8-byte header (at its base) and an 8-byte footer (at its usable end):
    //   header [base + 0]              = the previous chunk's stored end value (0 for the first chunk),
    //                                    forming a linked list walked backwards by EmitReclaimArenaChunks.
    //   footer [base + size - 8]       = the chunk's own base address, so the reclaim walk can recover a
    //                                    chunk's base from its end pointer WITHOUT assuming a fixed size.
    // Usable allocations occupy [base + 8, base + size - 8); the end slot holds base + size - 8. Chunks
    // are normally HeapChunkBytes, but a single allocation larger than that grows the chunk to fit
    // (see EmitHeapGrow) — the footer is what lets variable-sized chunks still be reclaimed.
    private const int ChunkHeaderBytes = 8;
    private const int ChunkFooterBytes = 8;
    private const int ChunkOverheadBytes = ChunkHeaderBytes + ChunkFooterBytes;

    /// <summary>
    /// Initializes a freshly OS-allocated chunk: writes the header (previous chunk's end) and the
    /// footer (self base), then points the given cursor/end slots at the usable region.
    /// </summary>
    private static void EmitHeapChunkSetup(LlvmCodegenState state, LlvmValueHandle chunkBase, LlvmValueHandle chunkSize, LlvmValueHandle prevEnd, LlvmValueHandle cursorSlot, LlvmValueHandle endSlot, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // Header: link to the previous chunk's end (0 for the first chunk).
        StoreMemory(state, chunkBase, 0, prevEnd, prefix + "_prev_end");
        // Usable end = base + size - footer; allocations run from base + header up to (not into) it.
        LlvmValueHandle chunkEnd = LlvmApi.BuildAdd(builder, chunkBase,
            LlvmApi.BuildSub(builder, chunkSize, LlvmApi.ConstInt(state.I64, ChunkFooterBytes, 0), prefix + "_usable_span"),
            prefix + "_end");
        // Footer at the usable end records this chunk's own base, so reclaim can go end -> base.
        StoreMemory(state, chunkEnd, 0, chunkBase, prefix + "_self_base");
        LlvmValueHandle cursorStart = LlvmApi.BuildAdd(builder, chunkBase,
            LlvmApi.ConstInt(state.I64, ChunkHeaderBytes, 0), prefix + "_cursor_start");
        LlvmApi.BuildStore(builder, cursorStart, cursorSlot);
        LlvmApi.BuildStore(builder, chunkEnd, endSlot);
    }

    private static void EmitHeapChunkInit(LlvmCodegenState state)
    {
        LlvmValueHandle chunkBase = EmitAllocateOsMemory(state, LlvmApi.ConstInt(state.I64, HeapChunkBytes, 0), "init_heap");
        EmitHeapChunkInitCheck(state, chunkBase);
        // First chunk has no predecessor (prev end = 0).
        EmitHeapChunkSetup(state, chunkBase, LlvmApi.ConstInt(state.I64, HeapChunkBytes, 0),
            LlvmApi.ConstInt(state.I64, 0, 0), state.HeapCursorSlot, state.HeapEndSlot, "init_heap");
    }

    /// <summary>
    /// Ensures the current heap chunk has enough space for sizeBytes.
    /// If cursor + size would exceed the chunk end, allocates new chunk(s) from the OS
    /// until the request fits in the current chunk.
    /// </summary>
    private static void EmitHeapEnsureSpace(LlvmCodegenState state, LlvmValueHandle sizeBytes)
        => EmitHeapEnsureSpace(state, sizeBytes, state.HeapCursorSlot, state.HeapEndSlot);

    private static void EmitHeapEnsureSpace(LlvmCodegenState state, LlvmValueHandle sizeBytes, LlvmValueHandle cursorSlot, LlvmValueHandle endSlot)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        var growBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "heap_grow");
        var continueBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "heap_ok");

        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, cursorSlot, "heap_check_cursor");
        LlvmValueHandle needed = LlvmApi.BuildAdd(builder, cursor, sizeBytes, "heap_check_needed");
        LlvmValueHandle heapEnd = LlvmApi.BuildLoad2(builder, state.I64, endSlot, "heap_end");
        LlvmValueHandle overflow = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt, needed, heapEnd, "heap_overflow");
        LlvmApi.BuildCondBr(builder, overflow, growBlock, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, growBlock);
        bool referenceCounted = cursorSlot.Ptr == state.RcArenaCursorSlot.Ptr;
        bool poisonFresh = PoisonsFreshArenaChunks(state, cursorSlot);
        LlvmValueHandle helper = GetOrEmitHeapGrowHelper(state, referenceCounted, poisonFresh);
        LlvmApi.BuildCall2(
            builder,
            HeapGrowHelperType(state),
            helper,
            [cursorSlot, endSlot, sizeBytes],
            "");
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
    }

    private const string HeapGrowHelperName = "__ashes_heap_grow";

    private static LlvmTypeHandle HeapGrowHelperType(LlvmCodegenState state) =>
        LlvmApi.FunctionType(
            LlvmApi.VoidTypeInContext(state.Target.Context),
            [state.I64Ptr, state.I64Ptr, state.I64]);

    private static LlvmValueHandle GetOrEmitHeapGrowHelper(LlvmCodegenState state, bool referenceCounted, bool poisonFresh)
    {
        string helperName = referenceCounted ? ReferenceCountedHeapGrowHelperName : poisonFresh ? ArenaPoisonHeapGrowHelperName : HeapGrowHelperName;
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, helperName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle fn = LlvmApi.AddFunction(state.Target.Module, helperName, HeapGrowHelperType(state));
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("nounwind"), 0));

        LlvmCodegenState helperState = state with
        {
            Function = fn,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            IsEntry = false,
        };
        LlvmBasicBlockHandle entryBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry");
        LlvmApi.PositionBuilderAtEnd(builder, entryBlock);
        EmitHeapGrow(
            helperState,
            LlvmApi.GetParam(fn, 0),
            LlvmApi.GetParam(fn, 1),
            LlvmApi.GetParam(fn, 2),
            referenceCounted,
            poisonFresh);
        LlvmApi.BuildRetVoid(builder);

        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        return fn;
    }

    private static readonly byte[] HeapAllocFailedMessage =
        "Runtime error: failed to allocate heap memory from OS\n"u8.ToArray();

    /// <summary>
    /// Allocates a new heap chunk from the OS and updates cursor/end globals.
    /// Writes the current chunk's base address into the new chunk's header so that
    /// <see cref="EmitRestoreArenaState"/> can walk back and reclaim abandoned chunks.
    /// </summary>
    private static void EmitHeapGrow(LlvmCodegenState state)
        => EmitHeapGrow(state, state.HeapCursorSlot, state.HeapEndSlot, LlvmApi.ConstInt(state.I64, 0, 0), referenceCounted: false, poisonFresh: ArenaPoisonEnabled);

    /// <summary>
    /// Allocates a new heap chunk large enough to satisfy an allocation of <paramref name="neededBytes"/>
    /// and links it after the current chunk. The chunk is normally <see cref="HeapChunkBytes"/>, but a
    /// single request larger than a standard chunk (e.g. a multi-megabyte regex substitution buffer)
    /// grows the chunk to <c>neededBytes + overhead</c> so the request fits — without this, the
    /// ensure-space loop would allocate one fixed chunk per iteration forever and exhaust memory.
    /// </summary>
    private static void EmitHeapGrow(LlvmCodegenState state, LlvmValueHandle cursorSlot, LlvmValueHandle endSlot, LlvmValueHandle neededBytes, bool referenceCounted, bool poisonFresh = false)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // Header link = the current chunk's end (0 on the to-space's first grow — harmless, to-space is
        // never reclaimed so the chain is never walked).
        LlvmValueHandle prevEnd = LlvmApi.BuildLoad2(builder, state.I64, endSlot, "grow_heap_prev_end");
        // chunkSize = max(HeapChunkBytes, 2*neededBytes + header + footer). The doubling headroom
        // lets a growing accumulator larger than a standard chunk keep extending in place
        // (ConcatStrTip) inside its chunk instead of forcing a new chunk per append — geometric
        // growth, amortized-linear copies. The extra half is virtual address space only: Linux and
        // Windows fault pages in lazily, so untouched headroom costs nothing.
        LlvmValueHandle fitSize = LlvmApi.BuildAdd(builder,
            LlvmApi.BuildMul(builder, neededBytes, LlvmApi.ConstInt(state.I64, 2, 0), "grow_heap_need2"),
            LlvmApi.ConstInt(state.I64, ChunkOverheadBytes, 0), "grow_heap_fit_size");
        LlvmValueHandle standard = LlvmApi.ConstInt(state.I64, HeapChunkBytes, 0);
        LlvmValueHandle fitsStandard = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, fitSize, standard, "grow_heap_fits_standard");
        LlvmValueHandle chunkSize = LlvmApi.BuildSelect(builder, fitsStandard, standard, fitSize, "grow_heap_chunk_size");
        LlvmValueHandle chunkBase = referenceCounted
            ? EmitAllocateReferenceCountedOsMemory(state, chunkSize, "grow_rc_heap")
            : EmitAllocateOsMemory(state, chunkSize, "grow_heap");
        EmitHeapChunkInitCheck(state, chunkBase);
        EmitHeapChunkSetup(state, chunkBase, chunkSize, prevEnd, cursorSlot, endSlot, "grow_heap");
        if (poisonFresh)
        {
            EmitArenaPoisonFreshChunk(state, chunkBase, chunkSize);
        }
    }

    /// <summary>
    /// Saves the current heap cursor and end pointers into local slots.
    /// Used at ownership scope entry for arena-based deallocation.
    /// A <paramref name="coroutineLoop"/> save (an async loop's per-iteration watermark) is a no-op
    /// under the legacy task driver — the matching restore/reclaim are no-ops there too.
    /// </summary>
    private static bool EmitSaveArenaState(LlvmCodegenState state, int cursorLocalSlot, int endLocalSlot, bool coroutineLoop = false)
    {
        if (coroutineLoop && !state.UseRunQueueScheduler)
        {
            return false;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, state.HeapCursorSlot, "arena_save_cursor");
        LlvmApi.BuildStore(builder, cursor, state.LocalSlots[cursorLocalSlot]);
        LlvmValueHandle end = LlvmApi.BuildLoad2(builder, state.I64, state.HeapEndSlot, "arena_save_end");
        LlvmApi.BuildStore(builder, end, state.LocalSlots[endLocalSlot]);
        return false;
    }

    /// <summary>
    /// Emits the runtime gate for a coroutine-loop arena reset: branches to a fresh "do it" block
    /// only while the scheduler flag word of the coroutine's task (local slot 0 is the state struct) is
    /// exactly <see cref="TaskStructLayout.SchedulerFlagLoopReset"/>: the scheduler adds the interleaved bit when another task shares
    /// the arena, where resetting to a stale watermark could free a sibling's live allocations.
    /// Returns the merge block; the caller emits the gated work and must branch to the merge block.
    /// </summary>
    private static LlvmBasicBlockHandle EmitLoopResetGate(LlvmCodegenState state, string prefix, out LlvmBasicBlockHandle doBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        doBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_do");
        LlvmBasicBlockHandle mergeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_merge");
        LlvmValueHandle taskPtr = LlvmApi.BuildLoad2(builder, state.I64, state.LocalSlots[0], prefix + "_task");
        LlvmValueHandle resetOk = LoadMemory(state, taskPtr, TaskStructLayout.LoopResetOk, prefix + "_ok");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, resetOk, LlvmApi.ConstInt(state.I64, (ulong)TaskStructLayout.SchedulerFlagLoopReset, 0), prefix + "_ok_cmp"),
            doBlock, mergeBlock);
        LlvmApi.PositionBuilderAtEnd(builder, doBlock);
        return mergeBlock;
    }

    /// <summary>
    /// Emits the runtime gate for a scope release that a suspension may separate from its save:
    /// branches to a fresh "do it" block only while the coroutine's task (local slot 0 is the state
    /// struct) does not carry <see cref="TaskStructLayout.SchedulerFlagInterleaved"/>. An interleaved
    /// task's siblings allocated above the saved watermark while it was parked, so rewinding to it
    /// would release their live values; the range stays allocated until a scope of the task awaiting
    /// the whole group releases it. Returns the merge block, positioned as for
    /// <see cref="EmitLoopResetGate"/>.
    /// </summary>
    private static LlvmBasicBlockHandle EmitAcrossSuspendReleaseGate(LlvmCodegenState state, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle doBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_do");
        LlvmBasicBlockHandle mergeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_merge");
        LlvmValueHandle taskPtr = LlvmApi.BuildLoad2(builder, state.I64, state.LocalSlots[0], prefix + "_task");
        LlvmValueHandle flags = LoadMemory(state, taskPtr, TaskStructLayout.LoopResetOk, prefix + "_flags");
        LlvmValueHandle interleaved = LlvmApi.BuildAnd(builder, flags,
            LlvmApi.ConstInt(state.I64, (ulong)TaskStructLayout.SchedulerFlagInterleaved, 0), prefix + "_interleaved");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, interleaved, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_alone"),
            doBlock, mergeBlock);
        LlvmApi.PositionBuilderAtEnd(builder, doBlock);
        return mergeBlock;
    }

    /// <summary>
    /// Restores the heap cursor and end pointers from local slots previously saved
    /// by <see cref="EmitSaveArenaState"/>. This resets the bump allocator to the
    /// scope-entry watermark, effectively freeing all heap memory allocated since
    /// the matching SaveArenaState.
    ///
    /// <para>
    /// Before resetting, the current heap end is saved to <paramref name="preRestoreEndSlot"/>
    /// so that a subsequent <see cref="EmitReclaimArenaChunks"/> can determine which
    /// OS chunks to free. This instruction does NOT free OS chunks itself — that is
    /// deferred to <see cref="EmitReclaimArenaChunks"/> so that any intervening
    /// <see cref="EmitCopyOutArena"/> can safely read from the not-yet-freed chunks.
    /// </para>
    /// </summary>
    private static bool EmitRestoreArenaState(LlvmCodegenState state, int cursorLocalSlot, int endLocalSlot, int preRestoreEndSlot, bool coroutineLoop = false, bool acrossSuspend = false)
    {
        if (coroutineLoop && !state.UseRunQueueScheduler)
        {
            return false;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle mergeBlock = default;
        bool gateAcrossSuspend = acrossSuspend && !coroutineLoop && state.UseRunQueueScheduler;
        if (coroutineLoop)
        {
            mergeBlock = EmitLoopResetGate(state, "loop_reset_restore", out _);
        }
        else if (gateAcrossSuspend)
        {
            mergeBlock = EmitAcrossSuspendReleaseGate(state, "scope_restore");
        }

        // Save the current heap end before resetting — needed by ReclaimArenaChunks.
        LlvmValueHandle currentEnd = LlvmApi.BuildLoad2(builder, state.I64, state.HeapEndSlot, "arena_pre_restore_end");
        LlvmApi.BuildStore(builder, currentEnd, state.LocalSlots[preRestoreEndSlot]);
        EmitArenaPoisonRecordCursor(state, preRestoreEndSlot);

        // Reset cursor and end globals to the saved watermark.
        LlvmValueHandle savedCursor = LlvmApi.BuildLoad2(builder, state.I64, state.LocalSlots[cursorLocalSlot], "arena_restore_cursor");
        LlvmValueHandle savedEnd = LlvmApi.BuildLoad2(builder, state.I64, state.LocalSlots[endLocalSlot], "arena_restore_end");
        if (RegionQuarantineEnabled)
        {
            EmitRegionQuarantineRecord(state, preRestoreEndSlot, savedCursor);
        }
        else
        {
            LlvmApi.BuildStore(builder, savedCursor, state.HeapCursorSlot);
            LlvmApi.BuildStore(builder, savedEnd, state.HeapEndSlot);
        }

        if (coroutineLoop || gateAcrossSuspend)
        {
            LlvmApi.BuildBr(builder, mergeBlock);
            LlvmApi.PositionBuilderAtEnd(builder, mergeBlock);
        }

        return false;
    }

    /// <summary>
    /// Frees OS chunks that were allocated between the saved watermark and the
    /// pre-restore heap state. Called AFTER <see cref="EmitRestoreArenaState"/> and
    /// any <see cref="EmitCopyOutArena"/> instructions.
    ///
    /// <para>
    /// When the pre-restore end matches the saved end (same chunk — fast path),
    /// no chunks need to be freed. When they differ (slow path), walks the chunk
    /// linked list from the pre-restore chunk back to the saved chunk, calling
    /// <c>munmap</c> (Linux) or <c>VirtualFree</c> (Windows) on each abandoned chunk.
    /// </para>
    /// </summary>
    private static bool EmitReclaimArenaChunks(LlvmCodegenState state, int savedEndSlot, int preRestoreEndSlot, bool coroutineLoop = false, bool acrossSuspend = false)
    {
        if (coroutineLoop && !state.UseRunQueueScheduler)
        {
            return false;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle loopMergeBlock = default;
        bool gateAcrossSuspend = acrossSuspend && !coroutineLoop && state.UseRunQueueScheduler;
        if (coroutineLoop)
        {
            // Same gate as the restore: if the reset was vetoed, the pre-restore slot holds garbage
            // and nothing above the watermark was abandoned — skip the walk entirely.
            loopMergeBlock = EmitLoopResetGate(state, "loop_reset_reclaim", out _);
        }
        else if (gateAcrossSuspend)
        {
            loopMergeBlock = EmitAcrossSuspendReleaseGate(state, "scope_reclaim");
        }

        LlvmValueHandle savedEnd = LlvmApi.BuildLoad2(builder, state.I64, state.LocalSlots[savedEndSlot], "reclaim_saved_end");
        LlvmValueHandle preRestoreEnd = LlvmApi.BuildLoad2(builder, state.I64, state.LocalSlots[preRestoreEndSlot], "reclaim_pre_restore_end");

        if (RegionQuarantineEnabled)
        {
            EmitRegionQuarantineRelease(state, preRestoreEndSlot, savedEnd, preRestoreEnd);
        }
        else
        {
            EmitArenaPoisonReleasedRange(state, preRestoreEndSlot, savedEnd, preRestoreEnd);
            EmitFreeAbandonedChunks(state, savedEnd, preRestoreEnd);
        }

        if (coroutineLoop || gateAcrossSuspend)
        {
            LlvmApi.BuildBr(builder, loopMergeBlock);
            LlvmApi.PositionBuilderAtEnd(builder, loopMergeBlock);
        }

        return false;
    }

    private static void EmitFreeAbandonedChunks(LlvmCodegenState state, LlvmValueHandle savedEnd, LlvmValueHandle preRestoreEnd)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // Fast path: same chunk — nothing to free.
        LlvmValueHandle sameChunk = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, preRestoreEnd, savedEnd, "reclaim_same_chunk");

        var freeChunksBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "reclaim_free_chunks");
        var reclaimDoneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "reclaim_done");
        LlvmApi.BuildCondBr(builder, sameChunk, reclaimDoneBlock, freeChunksBlock);

        // Slow path: abandoned chunks exist — use one module-level implementation instead of
        // making LLVM lower the same reclamation loop at every ownership-scope exit.
        LlvmApi.PositionBuilderAtEnd(builder, freeChunksBlock);
        LlvmValueHandle helper = GetOrEmitReclaimArenaChunksHelper(state);
        LlvmApi.BuildCall2(builder, ReclaimArenaChunksHelperType(state), helper, [savedEnd, preRestoreEnd], "");
        LlvmApi.BuildBr(builder, reclaimDoneBlock);

        // Merge point.
        LlvmApi.PositionBuilderAtEnd(builder, reclaimDoneBlock);
    }

    private const string ReclaimArenaChunksHelperName = "__ashes_reclaim_arena_chunks";

    private static LlvmTypeHandle ReclaimArenaChunksHelperType(LlvmCodegenState state) =>
        LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64, state.I64]);

    private static LlvmValueHandle GetOrEmitReclaimArenaChunksHelper(LlvmCodegenState state)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, ReclaimArenaChunksHelperName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle fn = LlvmApi.AddFunction(
            state.Target.Module,
            ReclaimArenaChunksHelperName,
            ReclaimArenaChunksHelperType(state));
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("nounwind"), 0));

        LlvmCodegenState helperState = state with
        {
            Function = fn,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            IsEntry = false,
        };
        LlvmValueHandle savedEnd = LlvmApi.GetParam(fn, 0);
        LlvmValueHandle preRestoreEnd = LlvmApi.GetParam(fn, 1);
        LlvmBasicBlockHandle entryBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry");
        LlvmBasicBlockHandle loopBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "reclaim_free_loop");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "reclaim_done");

        LlvmApi.PositionBuilderAtEnd(builder, entryBlock);
        LlvmValueHandle curEndSlot = EmitEntryScratchSlot(state, state.I64, "reclaim_cur_end_slot");
        LlvmApi.BuildStore(builder, preRestoreEnd, curEndSlot);
        LlvmApi.BuildBr(builder, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBlock);
        LlvmValueHandle curEnd = LlvmApi.BuildLoad2(builder, state.I64, curEndSlot, "reclaim_loop_cur_end");
        // curEnd points at the chunk's footer, which records the chunk's own base (chunks are
        // variable-sized, so the base cannot be reconstructed from a fixed size). The header at that
        // base links to the previous chunk's end. size = (curEnd + footer) - base.
        LlvmValueHandle curBase = LoadMemory(helperState, curEnd, 0, "reclaim_loop_cur_base");
        LlvmValueHandle prevEnd = LoadMemory(helperState, curBase, 0, "reclaim_loop_prev_end");
        LlvmValueHandle curSize = LlvmApi.BuildSub(builder,
            LlvmApi.BuildAdd(builder, curEnd, LlvmApi.ConstInt(state.I64, ChunkFooterBytes, 0), "reclaim_loop_cur_top"),
            curBase, "reclaim_loop_cur_size");
        EmitFreeOsMemory(helperState, curBase, curSize, "reclaim_free_chunk");
        LlvmValueHandle nextEnd = prevEnd;
        LlvmApi.BuildStore(builder, nextEnd, curEndSlot);
        LlvmValueHandle doneFreeing = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, nextEnd, savedEnd, "reclaim_loop_done");
        LlvmApi.BuildCondBr(builder, doneFreeing, doneBlock, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);

        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        return fn;
    }

    /// <summary>
    /// Copies a heap object to a fresh allocation at the current arena cursor.
    /// Used by the two-pass TCO back-edge copy-out (see the curried self-call path
    /// in <c>Lowering.cs</c>): in the up-pass it runs before <see cref="EmitRestoreArenaState"/>
    /// with the cursor above all sources; in the down-pass it runs after the reset
    /// (cursor at the watermark W) but before <see cref="EmitReclaimArenaChunks"/>,
    /// so OS chunks are not yet freed and the source bytes at <paramref name="srcTemp"/>
    /// remain physically readable. The two-pass caller guarantees the destination
    /// block never overlaps any not-yet-read source, so the forward memcpy is always
    /// safe. (A single round of down-copies is NOT safe with two or more fresh heap
    /// args: compacting the first arg to W can clobber a later arg's source.)
    ///
    /// <para>
    /// For strings (<paramref name="staticSizeBytes"/> == -1): reads the length field
    /// from the source object and allocates <c>8 + length</c> bytes.
    /// For fixed-size objects (<paramref name="staticSizeBytes"/> &gt; 0): allocates
    /// exactly <paramref name="staticSizeBytes"/> bytes (e.g. 16 for a cons cell).
    /// A nil (0) source pointer is passed through unchanged — this handles empty
    /// lists in TCO copy-out where the tail pointer is nil.
    /// </para>
    /// </summary>
    private static LlvmValueHandle EmitCopyOutArena(
        LlvmCodegenState state,
        int srcTemp,
        int staticSizeBytes,
        bool runtimeManaged = false)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle srcPtr = LoadTemp(state, srcTemp);

        // BigInt: size read from the header's limb count. Source is always a valid pointer (zero is a
        // {header:0} heap object, never null), like strings — no nil guard needed.
        if (staticSizeBytes == IrInst.CopyOutArena.BigIntSize)
        {
            return EmitCopyOutBigIntValue(state, srcPtr, runtimeManaged);
        }

        // Task-state struct: the total size is the one the source struct stores in its own header
        // word, guarded like the fixed-size objects below.
        if (staticSizeBytes == IrInst.CopyOutArena.TaskStateSize)
        {
            return EmitCopyOutTaskStateValue(state, srcPtr, runtimeManaged);
        }

        // Fixed-size objects (e.g. cons cells) may have a nil source pointer —
        // for example, an empty list tail in a TCO iteration. Guard against
        // copying from address 0 by branching around the alloc+memcpy.
        if (staticSizeBytes > 0)
        {
            LlvmValueHandle isNil = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
                srcPtr, LlvmApi.ConstInt(state.I64, 0, 0), "copy_out_nil_check");

            // Alloca to hold the result across both paths — no phi node binding
            // available; mem2reg promotes this to a phi automatically.
            LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "copy_out_result_slot");
            LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), resultSlot);

            var copyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "copy_out_do");
            var mergeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "copy_out_merge");
            LlvmApi.BuildCondBr(builder, isNil, mergeBlock, copyBlock);

            // Non-nil path: allocate and copy.
            LlvmApi.PositionBuilderAtEnd(builder, copyBlock);
            LlvmValueHandle sizeBytes = LlvmApi.ConstInt(state.I64, (ulong)staticSizeBytes, 0);
            LlvmValueHandle destPtr = runtimeManaged
                ? EmitRuntimeRcAllocDynamic(state, sizeBytes, "copy_out_rc")
                : EmitAllocDynamic(state, sizeBytes);
            LlvmValueHandle srcPtrBytes = LlvmApi.BuildIntToPtr(builder, srcPtr, state.I8Ptr, "copy_out_src_ptr");
            LlvmValueHandle destPtrBytes = LlvmApi.BuildIntToPtr(builder, destPtr, state.I8Ptr, "copy_out_dest_ptr");
            EmitMoveBytes(state, destPtrBytes, srcPtrBytes, sizeBytes, "copy_out");
            LlvmApi.BuildStore(builder, destPtr, resultSlot);
            LlvmApi.BuildBr(builder, mergeBlock);

            // Merge: load result (0 for nil path, destPtr for copy path).
            LlvmApi.PositionBuilderAtEnd(builder, mergeBlock);
            return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "copy_out_result");
        }

        // Dynamic size (strings): source is never nil — Ashes strings are always
        // heap-allocated {length, bytes} structs; the type system has no nullable
        // string representation, so every TStr value is a valid non-zero pointer.
        return EmitCopyOutStringValue(state, srcPtr, runtimeManaged);
    }

    /// <summary>
    /// Copies a task handle's whole task-state struct — header, coroutine function, captures and
    /// frame slots — into a fresh cell of the size the source struct stores in its own header word
    /// (<see cref="TaskStructLayout.FrameSizeBytes"/>). A nil source (an absent task slot) passes
    /// through as zero. The copy keeps every field the scheduler reads, so a handle carried across
    /// an arena reset still names a live task — and the struct words point into the iteration's
    /// arena, so the copy is detached right away: what its words name (the captured values among
    /// them) moves onto the counted heap while the arena still holds them, instead of at the fork
    /// that registers the copy a round later, when the reset has already reclaimed them. The copy's
    /// flag word records the detach, so every later detach of it is a no-op and its captured values
    /// gain no second reference.
    /// </summary>
    private static LlvmValueHandle EmitCopyOutTaskStateValue(LlvmCodegenState state, LlvmValueHandle srcPtr, bool runtimeManaged)
    {
        LlvmBuilderHandle builder = state.Target.Builder;

        LlvmValueHandle isNil = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            srcPtr, LlvmApi.ConstInt(state.I64, 0, 0), "task_state_nil_check");

        // Alloca to hold the result across both paths — no phi node binding
        // available; mem2reg promotes this to a phi automatically.
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "task_state_result_slot");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), resultSlot);

        var copyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "task_state_do");
        var mergeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "task_state_merge");
        LlvmApi.BuildCondBr(builder, isNil, mergeBlock, copyBlock);

        // Non-nil path: allocate the struct's own size and copy.
        LlvmApi.PositionBuilderAtEnd(builder, copyBlock);
        LlvmValueHandle sizeBytes = LoadMemory(state, srcPtr, TaskStructLayout.FrameSizeBytes, "task_state_size");
        LlvmValueHandle destPtr = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, sizeBytes, "task_state_rc")
            : EmitAllocDynamic(state, sizeBytes);
        LlvmValueHandle srcPtrBytes = LlvmApi.BuildIntToPtr(builder, srcPtr, state.I8Ptr, "task_state_src_ptr");
        LlvmValueHandle destPtrBytes = LlvmApi.BuildIntToPtr(builder, destPtr, state.I8Ptr, "task_state_dest_ptr");
        EmitMoveBytes(state, destPtrBytes, srcPtrBytes, sizeBytes, "task_state_copy");
        EmitDetachTaskContents(state, destPtr);
        StoreMemory(state, destPtr, TaskStructLayout.LoopResetOk,
            LlvmApi.BuildOr(builder,
                LoadMemory(state, destPtr, TaskStructLayout.LoopResetOk, "task_state_detached_flags"),
                LlvmApi.ConstInt(state.I64, (ulong)TaskStructLayout.SchedulerFlagContentsDetached, 0),
                "task_state_detached_mark"),
            "task_state_detached_store");
        LlvmApi.BuildStore(builder, destPtr, resultSlot);
        LlvmApi.BuildBr(builder, mergeBlock);

        // Merge: load result (0 for the nil path, destPtr for the copy path).
        LlvmApi.PositionBuilderAtEnd(builder, mergeBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "task_state_result");
    }

    /// <summary>
    /// Copies a string value ({length:i64, bytes…}) from the arena to a fresh allocation.
    /// Reads the length field to determine total size (8 + length), allocates that many bytes,
    /// and memcpy's the entire string. The source pointer must be non-nil.
    /// </summary>
    private static LlvmValueHandle EmitCopyOutStringValue(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr,
        bool runtimeManaged = false)
        => runtimeManaged
            ? EmitCopyOutRuntimeManagedStringValue(state, srcPtr)
            : EmitCopyOutStringValue(state, srcPtr, state.HeapCursorSlot, state.HeapEndSlot);

    private static LlvmValueHandle EmitCopyOutRuntimeManagedStringValue(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr)
    {
        LlvmValueHandle helper = GetOrEmitCopyOutRuntimeManagedStringHelper(state);
        return EmitSiteAttributedCall(state, () => LlvmApi.BuildCall2(
            state.Target.Builder,
            CopyOutRuntimeManagedStringHelperType(state),
            helper,
            [srcPtr, state.RcFreeListSlot, state.RcArenaCursorSlot, state.RcArenaEndSlot],
            "copy_out_rc_str_result"));
    }

    private const string CopyOutRuntimeManagedStringHelperName = "__ashes_copy_out_rc_string";

    private static LlvmTypeHandle CopyOutRuntimeManagedStringHelperType(LlvmCodegenState state) =>
        LlvmApi.FunctionType(state.I64, [state.I64, state.I64Ptr, state.I64Ptr, state.I64Ptr]);

    private static LlvmValueHandle GetOrEmitCopyOutRuntimeManagedStringHelper(LlvmCodegenState state)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, CopyOutRuntimeManagedStringHelperName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle fn = LlvmApi.AddFunction(
            state.Target.Module,
            CopyOutRuntimeManagedStringHelperName,
            CopyOutRuntimeManagedStringHelperType(state));
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("nounwind"), 0));

        LlvmCodegenState helperState = state with
        {
            Function = fn,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            RcFreeListSlot = LlvmApi.GetParam(fn, 1),
            RcArenaCursorSlot = LlvmApi.GetParam(fn, 2),
            RcArenaEndSlot = LlvmApi.GetParam(fn, 3),
            IsEntry = false,
        };
        LlvmBasicBlockHandle entryBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry");
        LlvmApi.PositionBuilderAtEnd(builder, entryBlock);
        LlvmApi.BuildRet(builder, EmitCopyOutRuntimeManagedStringValueBody(
            helperState,
            LlvmApi.GetParam(fn, 0)));

        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        return fn;
    }

    private static LlvmValueHandle EmitCopyOutRuntimeManagedStringValueBody(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle length = LoadStringLength(state, srcPtr, "copy_out_rc_str_len");
        LlvmValueHandle srcBytes = GetStringBytesPointer(state, srcPtr, "copy_out_rc_src");
        LlvmValueHandle size = LlvmApi.BuildAdd(builder, length, LlvmApi.ConstInt(state.I64, 8, 0), "copy_out_rc_str_total");
        LlvmValueHandle destination = EmitRuntimeRcAllocDynamic(state, size, "copy_out_rc_str");
        StoreMemory(state, destination, 0, length, "copy_out_rc_str_dest_len");
        LlvmValueHandle destinationBytes = GetStringBytesPointer(state, destination, "copy_out_rc_dest");
        EmitMoveBytes(state, destinationBytes, srcBytes, length, "copy_out_rc");
        return destination;
    }

    private static LlvmValueHandle EmitCopyOutStringValue(LlvmCodegenState state, LlvmValueHandle srcPtr, LlvmValueHandle cursorSlot, LlvmValueHandle endSlot)
    {
        // Materialize: read length and bytes via the accessors (which handle views), then build a
        // fresh OWNED string. This both copies an owned string out of the reclaimable region and
        // collapses a view into a self-contained owned string so it never dangles past a reset.
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle length = LoadStringLength(state, srcPtr, "copy_out_str_len");
        LlvmValueHandle srcBytes = GetStringBytesPointer(state, srcPtr, "copy_out_src");
        LlvmValueHandle dynSize = LlvmApi.BuildAdd(builder, length, LlvmApi.ConstInt(state.I64, 8, 0), "copy_out_str_total");
        LlvmValueHandle dynDest = EmitArenaValueAllocDynamic(state, dynSize, cursorSlot, endSlot);
        StoreMemory(state, dynDest, 0, length, "copy_out_str_dest_len");
        LlvmValueHandle dynDestBytes = GetStringBytesPointer(state, dynDest, "copy_out_dest");
        EmitMoveBytes(state, dynDestBytes, srcBytes, length, "copy_out");
        return dynDest;
    }

    /// <summary>
    /// Copies a BigInt value out of the arena to a fresh allocation. A BigInt is
    /// <c>{ i64 header = (negFlag&lt;&lt;32)|limbCount, i64 limb… }</c> in sign-magnitude, base 2^64 —
    /// a self-contained buffer with no internal pointers. The total size is <c>8 + limbCount * 8</c>
    /// (the normalized prefix), read from the header, and the whole thing is memcpy'd. The source
    /// pointer is always non-nil (BigInt zero is a header-0 heap object).
    /// </summary>
    private static LlvmValueHandle EmitCopyOutBigIntValue(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr,
        bool runtimeManaged = false)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle headerPtr = LlvmApi.BuildIntToPtr(builder, srcPtr, state.I64Ptr, "copy_out_bigint_hdr_ptr");
        LlvmValueHandle header = LlvmApi.BuildLoad2(builder, state.I64, headerPtr, "copy_out_bigint_hdr");
        LlvmValueHandle limbCount = LlvmApi.BuildAnd(builder, header, LlvmApi.ConstInt(state.I64, 0xFFFFFFFF, 0), "copy_out_bigint_limbs");
        LlvmValueHandle limbBytes = LlvmApi.BuildMul(builder, limbCount, LlvmApi.ConstInt(state.I64, 8, 0), "copy_out_bigint_limb_bytes");
        LlvmValueHandle size = LlvmApi.BuildAdd(builder, limbBytes, LlvmApi.ConstInt(state.I64, 8, 0), "copy_out_bigint_size");
        LlvmValueHandle dest = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, size, "copy_out_rc_bigint")
            : EmitArenaValueAllocDynamic(state, size);
        LlvmValueHandle srcBytes = LlvmApi.BuildIntToPtr(builder, srcPtr, state.I8Ptr, "copy_out_bigint_src");
        LlvmValueHandle destBytes = LlvmApi.BuildIntToPtr(builder, dest, state.I8Ptr, "copy_out_bigint_dest");
        EmitMoveBytes(state, destBytes, srcBytes, size, "copy_out_bigint");
        return dest;
    }

    /// <summary>
    /// Like <see cref="EmitCopyOutArena"/> but allocates the copy in the persistent blob region — a bump
    /// arena kept SEPARATE from the to-space NODE arena. Materialized heap leaf fields (Map keys/values)
    /// must persist past the per-iteration arena reset, but must not be interleaved with the fixed-size
    /// reuse nodes in to-space: interleaving variable-size blobs between nodes corrupts the in-place reuse
    /// rebuild (a node child pointer ends up addressing blob/scratch bytes). A nodes-only to-space matches
    /// the proven layout of copy-type (e.g. Int-keyed) maps. Only the dynamic-size (string) path is needed
    /// today (in-place-reuse key/value materialization). See <see cref="IrInst.CopyOutArenaToSpace"/>.
    /// </summary>
    // memcpy SizeBytes from *srcTemp into the existing cell at *destTemp (in-place value-cell reuse).
    private static bool EmitCopyFixedInto(LlvmCodegenState state, int destTemp, int srcTemp, int sizeBytes)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle destBytes = LlvmApi.BuildIntToPtr(builder, LoadTemp(state, destTemp), state.I8Ptr, "copy_into_dest");
        LlvmValueHandle srcBytes = LlvmApi.BuildIntToPtr(builder, LoadTemp(state, srcTemp), state.I8Ptr, "copy_into_src");
        EmitCopyBytes(state, destBytes, srcBytes, LlvmApi.ConstInt(state.I64, (ulong)sizeBytes, 0), "copy_into");
        return false;
    }

    private static LlvmValueHandle EmitCopyOutArenaToSpace(LlvmCodegenState state, int srcTemp, int staticSizeBytes)
    {
        LlvmValueHandle srcPtr = LoadTemp(state, srcTemp);
        if (staticSizeBytes > 0)
        {
            // Fixed-size shallow copy into the blob region (e.g. a tuple of copy-type elements: a flat
            // memcpy fully materializes it — there are no nested heap fields to follow).
            LlvmBuilderHandle builder = state.Target.Builder;
            LlvmValueHandle dest = EmitAlloc(state, staticSizeBytes, state.BlobCursorSlot, state.BlobEndSlot);
            LlvmValueHandle srcBytes = LlvmApi.BuildIntToPtr(builder, srcPtr, state.I8Ptr, "blob_copy_src");
            LlvmValueHandle destBytes = LlvmApi.BuildIntToPtr(builder, dest, state.I8Ptr, "blob_copy_dest");
            EmitCopyBytes(state, destBytes, srcBytes, LlvmApi.ConstInt(state.I64, (ulong)staticSizeBytes, 0), "blob_copy");
            return dest;
        }

        return EmitCopyOutStringValue(state, srcPtr, state.BlobCursorSlot, state.BlobEndSlot);
    }

    /// <summary>
    /// Variable-size in-place-or-fresh string/bytes value reuse on the update path. Overwrites the old
    /// blob at <paramref name="oldBlobTemp"/> in place only when the new string at
    /// <paramref name="srcTemp"/> fits the old owned blob's capacity AND that blob is in the current
    /// persistent blob chunk (a blob in the reclaimable main arena must not be overwritten — it dangles
    /// after the per-iteration arena reset). Otherwise materializes a fresh blob in the blob region.
    /// Bounds blob growth to the largest value per cell. See <see cref="IrInst.CopyStringIntoOrFresh"/>.
    /// </summary>
    private static LlvmValueHandle EmitCopyStringIntoOrFresh(LlvmCodegenState state, int oldBlobTemp, int srcTemp)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle oldPtr = LoadTemp(state, oldBlobTemp);
        LlvmValueHandle srcPtr = LoadTemp(state, srcTemp);
        LlvmValueHandle newLen = LoadStringLength(state, srcPtr, "cstr_new_len");
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "cstr_result");

        var checkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "cstr_check");
        var inPlaceBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "cstr_in_place");
        var freshBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "cstr_fresh");
        var continueBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "cstr_continue");

        // The blob region may be empty (end == 0); skip the footer read and go fresh in that case.
        LlvmValueHandle blobEnd = LlvmApi.BuildLoad2(builder, state.I64, state.BlobEndSlot, "cstr_blob_end");
        LlvmValueHandle blobLive = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, blobEnd, LlvmApi.ConstInt(state.I64, 0, 0), "cstr_blob_live");
        LlvmApi.BuildCondBr(builder, blobLive, checkBlock, freshBlock);

        // Safe to reuse in place iff the new value fits AND the old blob is in the current blob chunk
        // ([base, cursor); base is the footer stored at blob_end). A blob in the reclaimable main arena,
        // or in an earlier blob chunk, falls through to a fresh allocation — sound, only a missed reuse.
        LlvmApi.PositionBuilderAtEnd(builder, checkBlock);
        LlvmValueHandle oldCap = LoadStringLength(state, oldPtr, "cstr_old_cap"); // owned blob: length == capacity
        LlvmValueHandle fits = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, newLen, oldCap, "cstr_fits");
        LlvmValueHandle blobCursor = LlvmApi.BuildLoad2(builder, state.I64, state.BlobCursorSlot, "cstr_blob_cursor");
        LlvmValueHandle chunkBase = LoadMemory(state, blobEnd, 0, "cstr_chunk_base"); // footer at end = chunk base
        LlvmValueHandle geBase = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge, oldPtr, chunkBase, "cstr_ge_base");
        LlvmValueHandle ltCursor = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, oldPtr, blobCursor, "cstr_lt_cursor");
        LlvmValueHandle inChunk = LlvmApi.BuildAnd(builder, geBase, ltCursor, "cstr_in_chunk");
        LlvmValueHandle safe = LlvmApi.BuildAnd(builder, fits, inChunk, "cstr_safe");
        LlvmApi.BuildCondBr(builder, safe, inPlaceBlock, freshBlock);

        // In place: rewrite the old owned blob's header to the new length (owned — LoadStringLength masks
        // the view bit) and copy the new bytes into it.
        LlvmApi.PositionBuilderAtEnd(builder, inPlaceBlock);
        StoreMemory(state, oldPtr, 0, newLen, "cstr_in_place_len");
        LlvmValueHandle destBytes = GetStringBytesPointer(state, oldPtr, "cstr_in_place_dest");
        LlvmValueHandle srcBytes = GetStringBytesPointer(state, srcPtr, "cstr_in_place_src");
        EmitMoveBytes(state, destBytes, srcBytes, newLen, "cstr_in_place");
        LlvmApi.BuildStore(builder, oldPtr, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        // Fresh: materialize a fresh owned blob in the persistent blob region.
        LlvmApi.PositionBuilderAtEnd(builder, freshBlock);
        LlvmValueHandle fresh = EmitCopyOutStringValue(state, srcPtr, state.BlobCursorSlot, state.BlobEndSlot);
        LlvmApi.BuildStore(builder, fresh, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "cstr_result_value");
    }

    /// <summary>
    /// Fixed-size in-place-or-fresh value-cell reuse on the update path — the region-guarded form of
    /// <see cref="EmitCopyFixedInto"/>. Overwrites the old cell at <paramref name="oldBlobTemp"/> with
    /// <paramref name="sizeBytes"/> bytes only when it is in the current persistent blob chunk; otherwise
    /// materializes a fresh cell in the blob region. See <see cref="IrInst.CopyFixedIntoOrFresh"/>.
    /// </summary>
    private static LlvmValueHandle EmitCopyFixedIntoOrFresh(LlvmCodegenState state, int oldBlobTemp, int srcTemp, int sizeBytes)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle oldPtr = LoadTemp(state, oldBlobTemp);
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "cfif_result");

        var checkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "cfif_check");
        var inPlaceBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "cfif_in_place");
        var freshBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "cfif_fresh");
        var continueBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "cfif_continue");

        // The blob region may be empty (end == 0); skip the footer read and go fresh in that case.
        LlvmValueHandle blobEnd = LlvmApi.BuildLoad2(builder, state.I64, state.BlobEndSlot, "cfif_blob_end");
        LlvmValueHandle blobLive = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, blobEnd, LlvmApi.ConstInt(state.I64, 0, 0), "cfif_blob_live");
        LlvmApi.BuildCondBr(builder, blobLive, checkBlock, freshBlock);

        // In place only if the old cell is in the current persistent blob chunk ([base, cursor); base is
        // the footer at blob_end). A cell in the reclaimable main arena or an earlier chunk falls back to
        // a fresh allocation — sound, only a missed reuse.
        LlvmApi.PositionBuilderAtEnd(builder, checkBlock);
        LlvmValueHandle blobCursor = LlvmApi.BuildLoad2(builder, state.I64, state.BlobCursorSlot, "cfif_blob_cursor");
        LlvmValueHandle chunkBase = LoadMemory(state, blobEnd, 0, "cfif_chunk_base"); // footer at end = chunk base
        LlvmValueHandle geBase = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge, oldPtr, chunkBase, "cfif_ge_base");
        LlvmValueHandle ltCursor = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, oldPtr, blobCursor, "cfif_lt_cursor");
        LlvmValueHandle inChunk = LlvmApi.BuildAnd(builder, geBase, ltCursor, "cfif_in_chunk");
        LlvmApi.BuildCondBr(builder, inChunk, inPlaceBlock, freshBlock);

        // In place: overwrite the old cell's bytes.
        LlvmApi.PositionBuilderAtEnd(builder, inPlaceBlock);
        LlvmValueHandle destBytes = LlvmApi.BuildIntToPtr(builder, oldPtr, state.I8Ptr, "cfif_dest");
        LlvmValueHandle srcBytes = LlvmApi.BuildIntToPtr(builder, LoadTemp(state, srcTemp), state.I8Ptr, "cfif_src");
        EmitCopyBytes(state, destBytes, srcBytes, LlvmApi.ConstInt(state.I64, (ulong)sizeBytes, 0), "cfif_in_place");
        LlvmApi.BuildStore(builder, oldPtr, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        // Fresh: materialize a fresh fixed-size cell in the blob region.
        LlvmApi.PositionBuilderAtEnd(builder, freshBlock);
        LlvmValueHandle fresh = EmitCopyOutArenaToSpace(state, srcTemp, sizeBytes);
        LlvmApi.BuildStore(builder, fresh, resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "cfif_result_value");
    }

    /// <summary>
    /// Deep-copies an entire cons-cell chain out of the arena. Uses a three-phase
    /// approach to avoid aliasing between source and destination cells (which share
    /// the same arena region after RestoreArenaState resets the cursor):
    /// <para>
    /// <b>Count:</b> Walk the source list to count cells (N).
    /// </para>
    /// <para>
    /// <b>Cache:</b> Stack-allocate N i64 slots via dynamic alloca, then
    /// walk the source list again, storing each head value into the buffer. After
    /// this phase all source data has been read; the buffer is on the stack, not
    /// in the arena, so it is safe from arena overwrites.
    /// </para>
    /// <para>
    /// <b>Build:</b> Allocate N fresh 16-byte arena cells, populating each
    /// from the cached head values and linking tail pointers. When
    /// <paramref name="headCopy"/> is <see cref="ListHeadCopyKind.String"/>, each
    /// cached head (a string pointer) is also copied to a fresh allocation. When
    /// <paramref name="headCopy"/> is <see cref="ListHeadCopyKind.InnerList"/>, each
    /// cached head (an inner list pointer) is deep-copied recursively with inline heads.
    /// </para>
    /// </summary>
    private static LlvmValueHandle EmitCopyOutList(LlvmCodegenState state, int srcTemp, ListHeadCopyKind headCopy, bool runtimeManaged)
        => EmitCopyOutListCore(state, LoadTemp(state, srcTemp), headCopy, runtimeManaged, "copy_list");

    /// <summary>
    /// Shared three-phase copy-out over a cons-cell chain given as a pointer value: nil guard,
    /// then the count, cache, and build phases, all named under <paramref name="prefix"/>.
    /// </summary>
    private static LlvmValueHandle EmitCopyOutListCore(LlvmCodegenState state, LlvmValueHandle srcPtr, ListHeadCopyKind headCopy, bool runtimeManaged, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);

        // Guard: if the source list is nil, return nil immediately.
        LlvmValueHandle srcIsNil = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            srcPtr, zero, prefix + "_src_nil");
        LlvmValueHandle overallResultSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_overall_result");
        LlvmApi.BuildStore(builder, zero, overallResultSlot);
        var copyListStart = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_start");
        var copyListFinal = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_final");
        LlvmApi.BuildCondBr(builder, srcIsNil, copyListFinal, copyListStart);

        LlvmApi.PositionBuilderAtEnd(builder, copyListStart);

        // A reference-counted copy stops at the first reference-counted cell and shares the rest of
        // the chain: a reference-counted cell never points into the arena, so everything from there
        // on is already owned by reference counts, and copying it again would make a loop that
        // conses onto such a list quadratic.
        var (totalCells, sharedSuffix) = EmitCopyOutListCoreCount(state, srcPtr, runtimeManaged, prefix);
        if (runtimeManaged)
        {
            var copyPrefix = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_copy_prefix");
            var shareWhole = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_share_whole");
            LlvmApi.BuildCondBr(builder,
                LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, totalCells, zero, prefix + "_nothing_to_copy"),
                shareWhole,
                copyPrefix);

            LlvmApi.PositionBuilderAtEnd(builder, shareWhole);
            LlvmApi.BuildStore(builder, EmitRuntimeRcDup(state, srcPtr), overallResultSlot);
            LlvmApi.BuildBr(builder, copyListFinal);

            LlvmApi.PositionBuilderAtEnd(builder, copyPrefix);
        }

        var (headBufAddr, headBufBytes, headBufIsOsSlot, headBuf) =
            EmitCopyOutListCoreCacheHeads(state, srcPtr, totalCells, headCopy, runtimeManaged, prefix);
        var (firstCell, lastCell) = EmitCopyOutListCoreBuild(state, headBuf, totalCells, headCopy, runtimeManaged, prefix);

        // Done
        EmitListHeadCacheFree(state, headBufAddr, headBufBytes, headBufIsOsSlot, prefix + "_head_buf");
        if (runtimeManaged)
        {
            EmitCopyOutListLinkSharedSuffix(state, lastCell, sharedSuffix, prefix);
        }

        LlvmApi.BuildStore(builder, firstCell, overallResultSlot);
        LlvmApi.BuildBr(builder, copyListFinal);

        LlvmApi.PositionBuilderAtEnd(builder, copyListFinal);
        return LlvmApi.BuildLoad2(builder, state.I64, overallResultSlot, prefix + "_result_val");
    }

    /// <summary>
    /// Points the last copied cell at the shared reference-counted suffix, taking a reference to it,
    /// when the source chain had one.
    /// </summary>
    private static void EmitCopyOutListLinkSharedSuffix(LlvmCodegenState state, LlvmValueHandle lastCell, LlvmValueHandle sharedSuffix, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        var linkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_link_shared");
        var linkedBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_linked_shared");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, sharedSuffix, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_has_shared"),
            linkBlock,
            linkedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, linkBlock);
        StoreListTail(state, lastCell, EmitRuntimeRcDup(state, sharedSuffix), prefix + "_store_shared_tail");
        LlvmApi.BuildBr(builder, linkedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, linkedBlock);
    }

    /// <summary>
    /// Whether a walk over a source chain has reached its end: the empty list, or, for a
    /// reference-counted copy, the first reference-counted cell.
    /// </summary>
    private static LlvmValueHandle EmitCopyOutListWalkEnd(LlvmCodegenState state, LlvmValueHandle current, bool stopAtReferenceCounted, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle isNil = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            current, LlvmApi.ConstInt(state.I64, 0, 0), name + "_nil");
        if (!stopAtReferenceCounted)
        {
            return isNil;
        }

        LlvmValueHandle isReferenceCounted = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            HasCellOwners(state) ? EmitIsOwnReferenceCounted(state, NormalizeToI64(state, current), name + "_rc") : EmitIsReferenceCounted(state, current, name + "_rc"),
            LlvmApi.ConstInt(state.I64, 0, 0), name + "_rc_flag");
        return LlvmApi.BuildOr(builder, isNil, isReferenceCounted, name + "_end");
    }

    /// <summary>
    /// Count phase of <see cref="EmitCopyOutListCore"/>: walks the source chain and returns the cell
    /// count, and the cell the walk stopped at (the empty list unless a reference-counted copy
    /// reached a reference-counted cell).
    /// </summary>
    private static (LlvmValueHandle Count, LlvmValueHandle StopCell) EmitCopyOutListCoreCount(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr,
        bool stopAtReferenceCounted,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle one = LlvmApi.ConstInt(state.I64, 1, 0);

        // Count source cells
        LlvmValueHandle countSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_count");
        LlvmApi.BuildStore(builder, zero, countSlot);
        LlvmValueHandle countCurSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_count_cur");
        LlvmApi.BuildStore(builder, srcPtr, countCurSlot);

        var countHead = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_count_head");
        var countBody = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_count_body");
        var countDone = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_count_done");
        LlvmApi.BuildBr(builder, countHead);

        LlvmApi.PositionBuilderAtEnd(builder, countHead);
        LlvmValueHandle countCur = LlvmApi.BuildLoad2(builder, state.I64, countCurSlot, prefix + "_count_cur_val");
        LlvmApi.BuildCondBr(builder,
            EmitCopyOutListWalkEnd(state, countCur, stopAtReferenceCounted, prefix + "_count"),
            countDone,
            countBody);

        LlvmApi.PositionBuilderAtEnd(builder, countBody);
        LlvmValueHandle oldCount = LlvmApi.BuildLoad2(builder, state.I64, countSlot, prefix + "_count_old");
        LlvmValueHandle newCount = LlvmApi.BuildAdd(builder, oldCount, one, prefix + "_count_inc");
        LlvmApi.BuildStore(builder, newCount, countSlot);
        LlvmValueHandle countTail = LoadListTail(state, countCur, prefix + "_count_tail");
        LlvmApi.BuildStore(builder, countTail, countCurSlot);
        LlvmApi.BuildBr(builder, countHead);

        LlvmApi.PositionBuilderAtEnd(builder, countDone);
        return (
            LlvmApi.BuildLoad2(builder, state.I64, countSlot, prefix + "_total_cells"),
            LlvmApi.BuildLoad2(builder, state.I64, countCurSlot, prefix + "_stop_cell"));
    }

    /// <summary>
    /// Cache phase of <see cref="EmitCopyOutListCore"/>. Inline heads are cached as values. String
    /// heads are materialized completely in scratch memory before arena allocations begin; caching
    /// only their pointers would let an earlier destination allocation overwrite a later source
    /// string before it was copied.
    /// </summary>
    private static (LlvmValueHandle BufAddr, LlvmValueHandle TotalBytes, LlvmValueHandle IsOsSlot, LlvmValueHandle HeadBuf) EmitCopyOutListCoreCacheHeads(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr,
        LlvmValueHandle totalCells,
        ListHeadCopyKind headCopy,
        bool stopAtReferenceCounted,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle one = LlvmApi.ConstInt(state.I64, 1, 0);

        LlvmValueHandle headWords =
            EmitCopyOutListHeadCacheWords(state, srcPtr, totalCells, headCopy, stopAtReferenceCounted, prefix);

        // Cache head values and, for strings, their complete objects into scratch memory (stack
        // when small, OS memory when large).
        var (headBufAddr, headBufBytes, headBufIsOsSlot) =
            EmitListHeadCacheAlloc(state, headWords, prefix + "_head_buf");
        LlvmValueHandle headBuf = LlvmApi.BuildIntToPtr(builder, headBufAddr, state.I8Ptr, prefix + "_head_buf_ptr");
        LlvmValueHandle cacheCurSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_cache_cur");
        LlvmApi.BuildStore(builder, srcPtr, cacheCurSlot);
        LlvmValueHandle cacheIdxSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_cache_idx");
        LlvmApi.BuildStore(builder, zero, cacheIdxSlot);
        LlvmValueHandle stringOffsetSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_string_offset");
        LlvmApi.BuildStore(builder,
            LlvmApi.BuildMul(builder, totalCells, LlvmApi.ConstInt(state.I64, 8, 0), prefix + "_head_slots_end"),
            stringOffsetSlot);

        var cacheHead = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_cache_head");
        var cacheBody = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_cache_body");
        var cacheDone = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_cache_done");
        LlvmApi.BuildBr(builder, cacheHead);

        LlvmApi.PositionBuilderAtEnd(builder, cacheHead);
        LlvmValueHandle cacheCur = LlvmApi.BuildLoad2(builder, state.I64, cacheCurSlot, prefix + "_cache_cur_val");
        LlvmApi.BuildCondBr(builder,
            EmitCopyOutListWalkEnd(state, cacheCur, stopAtReferenceCounted, prefix + "_cache"),
            cacheDone,
            cacheBody);

        LlvmApi.PositionBuilderAtEnd(builder, cacheBody);
        LlvmValueHandle headVal = LoadListHead(state, cacheCur, prefix + "_cache_head_val");
        LlvmValueHandle cacheIdx = LlvmApi.BuildLoad2(builder, state.I64, cacheIdxSlot, prefix + "_cache_idx_val");
        LlvmValueHandle bufSlot = LlvmApi.BuildGEP2(builder, state.I64, headBuf, [cacheIdx], prefix + "_buf_slot");
        if (headCopy == ListHeadCopyKind.String)
        {
            EmitCopyOutListCacheStringHead(
                state, headBuf, bufSlot, headVal, stringOffsetSlot, prefix);
        }
        else
        {
            LlvmApi.BuildStore(builder, headVal, bufSlot);
        }
        LlvmValueHandle nextCacheIdx = LlvmApi.BuildAdd(builder, cacheIdx, one, prefix + "_cache_idx_inc");
        LlvmApi.BuildStore(builder, nextCacheIdx, cacheIdxSlot);
        LlvmValueHandle cacheTail = LoadListTail(state, cacheCur, prefix + "_cache_tail");
        LlvmApi.BuildStore(builder, cacheTail, cacheCurSlot);
        LlvmApi.BuildBr(builder, cacheHead);

        LlvmApi.PositionBuilderAtEnd(builder, cacheDone);
        return (headBufAddr, headBufBytes, headBufIsOsSlot, headBuf);
    }

    private static LlvmValueHandle EmitCopyOutListHeadCacheWords(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr,
        LlvmValueHandle totalCells,
        ListHeadCopyKind headCopy,
        bool stopAtReferenceCounted,
        string prefix)
    {
        if (headCopy != ListHeadCopyKind.String)
        {
            return totalCells;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle stringBytes = EmitCopyOutListStringCacheBytes(state, srcPtr, stopAtReferenceCounted, prefix);
        LlvmValueHandle totalBytes = LlvmApi.BuildAdd(builder,
            LlvmApi.BuildMul(builder, totalCells,
                LlvmApi.ConstInt(state.I64, 8, 0), prefix + "_head_slots_bytes"),
            stringBytes,
            prefix + "_cache_total_bytes");
        return LlvmApi.BuildLShr(builder,
            LlvmApi.BuildAdd(builder, totalBytes,
                LlvmApi.ConstInt(state.I64, 7, 0), prefix + "_cache_total_plus7"),
            LlvmApi.ConstInt(state.I64, 3, 0),
            prefix + "_cache_total_words");
    }

    private static void EmitCopyOutListCacheStringHead(
        LlvmCodegenState state,
        LlvmValueHandle headBuf,
        LlvmValueHandle bufSlot,
        LlvmValueHandle headVal,
        LlvmValueHandle stringOffsetSlot,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle stringLength = LoadStringLength(state, headVal, prefix + "_cache_string_len");
        LlvmValueHandle stringSize = AlignRuntimeSize(state,
            LlvmApi.BuildAdd(builder, stringLength,
                LlvmApi.ConstInt(state.I64, 8, 0), prefix + "_cache_string_size"),
            prefix + "_cache_string_aligned");
        LlvmValueHandle stringOffset =
            LlvmApi.BuildLoad2(builder, state.I64, stringOffsetSlot, prefix + "_cache_string_offset");
        LlvmValueHandle scratchStringPtr =
            LlvmApi.BuildGEP2(builder, state.I8, headBuf, [stringOffset], prefix + "_cache_string_ptr");
        LlvmValueHandle scratchStringAddr =
            LlvmApi.BuildPtrToInt(builder, scratchStringPtr, state.I64, prefix + "_cache_string_addr");
        StoreMemory(state, scratchStringAddr, 0, stringLength, prefix + "_cache_string_header");
        LlvmValueHandle scratchBytes = LlvmApi.BuildGEP2(builder, state.I8, scratchStringPtr,
            [LlvmApi.ConstInt(state.I64, 8, 0)], prefix + "_cache_string_bytes");
        LlvmValueHandle sourceBytes = GetStringBytesPointer(state, headVal, prefix + "_cache_string_source");
        EmitCopyBytes(state, scratchBytes, sourceBytes, stringLength, prefix + "_cache_string_copy");
        LlvmApi.BuildStore(builder, scratchStringAddr, bufSlot);
        LlvmApi.BuildStore(builder,
            LlvmApi.BuildAdd(builder, stringOffset, stringSize, prefix + "_cache_string_next"),
            stringOffsetSlot);
    }

    /// <summary>
    /// Returns the aligned scratch bytes needed to snapshot every string head in a source list.
    /// </summary>
    private static LlvmValueHandle EmitCopyOutListStringCacheBytes(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr,
        bool stopAtReferenceCounted,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle bytesSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_string_bytes");
        LlvmApi.BuildStore(builder, zero, bytesSlot);
        LlvmValueHandle currentSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_string_count_cur");
        LlvmApi.BuildStore(builder, srcPtr, currentSlot);

        LlvmBasicBlockHandle headBlock =
            LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_string_count_head");
        LlvmBasicBlockHandle bodyBlock =
            LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_string_count_body");
        LlvmBasicBlockHandle doneBlock =
            LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_string_count_done");
        LlvmApi.BuildBr(builder, headBlock);

        LlvmApi.PositionBuilderAtEnd(builder, headBlock);
        LlvmValueHandle current =
            LlvmApi.BuildLoad2(builder, state.I64, currentSlot, prefix + "_string_count_cur_val");
        LlvmApi.BuildCondBr(builder,
            EmitCopyOutListWalkEnd(state, current, stopAtReferenceCounted, prefix + "_string_count"),
            doneBlock,
            bodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, bodyBlock);
        LlvmValueHandle stringHead = LoadListHead(state, current, prefix + "_string_count_value");
        LlvmValueHandle stringLength = LoadStringLength(state, stringHead, prefix + "_string_count_len");
        LlvmValueHandle stringSize = AlignRuntimeSize(state,
            LlvmApi.BuildAdd(builder, stringLength, LlvmApi.ConstInt(state.I64, 8, 0), prefix + "_string_count_size"),
            prefix + "_string_count_aligned");
        LlvmApi.BuildStore(builder,
            LlvmApi.BuildAdd(builder,
                LlvmApi.BuildLoad2(builder, state.I64, bytesSlot, prefix + "_string_bytes_old"),
                stringSize,
                prefix + "_string_bytes_next"),
            bytesSlot);
        LlvmApi.BuildStore(builder, LoadListTail(state, current, prefix + "_string_count_tail"), currentSlot);
        LlvmApi.BuildBr(builder, headBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, bytesSlot, prefix + "_string_bytes_total");
    }

    /// <summary>Build phase of <see cref="EmitCopyOutListCore"/>: allocates and links the destination cells from the cached heads, returning the first and last cells.</summary>
    private static (LlvmValueHandle First, LlvmValueHandle Last) EmitCopyOutListCoreBuild(LlvmCodegenState state, LlvmValueHandle headBuf, LlvmValueHandle totalCells, ListHeadCopyKind headCopy, bool runtimeManaged, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle one = LlvmApi.ConstInt(state.I64, 1, 0);
        LlvmValueHandle cellSize = LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.List.FixedAllocationSizeBytes, 0);

        // Build destination list from cached head values
        // Arena allocations happen here. Source cells are never read again.
        LlvmValueHandle buildIdxSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_build_idx");
        LlvmApi.BuildStore(builder, zero, buildIdxSlot);
        LlvmValueHandle prevCellSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_prev");
        LlvmApi.BuildStore(builder, zero, prevCellSlot);

        // Eagerly allocate the first cell from headBuf[0].
        LlvmValueHandle firstHeadSlot = LlvmApi.BuildGEP2(builder, state.I64, headBuf, [zero], prefix + "_first_head_slot");
        LlvmValueHandle firstHeadVal = LlvmApi.BuildLoad2(builder, state.I64, firstHeadSlot, prefix + "_first_head_val");
        LlvmValueHandle firstHeadCopied = EmitCopyOutListHead(state, firstHeadVal, headCopy, runtimeManaged);
        LlvmValueHandle firstCell = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, cellSize, prefix + "_first_rc")
            : EmitAllocDynamic(state, cellSize);
        StoreListHead(state, firstCell, firstHeadCopied, prefix + "_store_first_head");
        StoreListTail(state, firstCell, zero, prefix + "_store_first_tail");
        LlvmApi.BuildStore(builder, firstCell, prevCellSlot);
        LlvmApi.BuildStore(builder, one, buildIdxSlot);

        var buildHead = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_build_head");
        var buildBody = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_build_body");
        var buildDone = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_build_done");
        LlvmApi.BuildBr(builder, buildHead);

        LlvmApi.PositionBuilderAtEnd(builder, buildHead);
        LlvmValueHandle buildIdx = LlvmApi.BuildLoad2(builder, state.I64, buildIdxSlot, prefix + "_build_idx_val");
        LlvmValueHandle buildDoneCheck = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge,
            buildIdx, totalCells, prefix + "_build_done_check");
        LlvmApi.BuildCondBr(builder, buildDoneCheck, buildDone, buildBody);

        LlvmApi.PositionBuilderAtEnd(builder, buildBody);
        LlvmValueHandle buildHeadSlot = LlvmApi.BuildGEP2(builder, state.I64, headBuf, [buildIdx], prefix + "_build_head_slot");
        LlvmValueHandle buildHeadVal = LlvmApi.BuildLoad2(builder, state.I64, buildHeadSlot, prefix + "_build_head_val");
        LlvmValueHandle buildHeadCopied = EmitCopyOutListHead(state, buildHeadVal, headCopy, runtimeManaged);
        LlvmValueHandle newCell = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, cellSize, prefix + "_cell_rc")
            : EmitAllocDynamic(state, cellSize);
        StoreListHead(state, newCell, buildHeadCopied, prefix + "_store_head");
        StoreListTail(state, newCell, zero, prefix + "_store_tail");

        // Link: prevCell.tail = newCell
        LlvmValueHandle prevCell = LlvmApi.BuildLoad2(builder, state.I64, prevCellSlot, prefix + "_prev_val");
        StoreListTail(state, prevCell, newCell, prefix + "_link_tail");

        // Advance
        LlvmApi.BuildStore(builder, newCell, prevCellSlot);
        LlvmValueHandle nextBuildIdx = LlvmApi.BuildAdd(builder, buildIdx, one, prefix + "_build_idx_inc");
        LlvmApi.BuildStore(builder, nextBuildIdx, buildIdxSlot);
        LlvmApi.BuildBr(builder, buildHead);

        LlvmApi.PositionBuilderAtEnd(builder, buildDone);
        return (firstCell, LlvmApi.BuildLoad2(builder, state.I64, prevCellSlot, prefix + "_last_cell"));
    }

    /// <summary>
    /// Allocates the head-cache buffer for a list copy-out. Small lists cache on the stack
    /// (dynamic alloca, as before); lists whose cache exceeds 32 KB get an OS allocation instead —
    /// an unbounded dynamic alloca overflows the default 8 MB stack past ~1M cells, and entry-frame
    /// allocas are never popped, so consecutive top-level list copies compound until the crash.
    /// Returns the buffer address (i64), the byte size, and the slot recording whether the buffer
    /// must be released via <see cref="EmitListHeadCacheFree"/>.
    /// </summary>
    private static (LlvmValueHandle BufAddr, LlvmValueHandle TotalBytes, LlvmValueHandle IsOsSlot) EmitListHeadCacheAlloc(
        LlvmCodegenState state, LlvmValueHandle totalCells, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle one = LlvmApi.ConstInt(state.I64, 1, 0);
        LlvmValueHandle totalBytes = LlvmApi.BuildMul(builder, totalCells,
            LlvmApi.ConstInt(state.I64, 8, 0), prefix + "_bytes");

        LlvmValueHandle bufAddrSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_addr_slot");
        LlvmValueHandle isOsSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_isos_slot");

        LlvmValueHandle isLarge = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt,
            totalBytes, LlvmApi.ConstInt(state.I64, 32768, 0), prefix + "_is_large");
        var osBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_os");
        var stackBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_stack");
        var contBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_cont");
        LlvmApi.BuildCondBr(builder, isLarge, osBlock, stackBlock);

        LlvmApi.PositionBuilderAtEnd(builder, stackBlock);
        LlvmValueHandle stackBuf = LlvmApi.BuildArrayAlloca(builder, state.I64, totalCells, prefix + "_stack_buf");
        LlvmApi.BuildStore(builder, LlvmApi.BuildPtrToInt(builder, stackBuf, state.I64, prefix + "_stack_addr"), bufAddrSlot);
        LlvmApi.BuildStore(builder, zero, isOsSlot);
        LlvmApi.BuildBr(builder, contBlock);

        LlvmApi.PositionBuilderAtEnd(builder, osBlock);
        LlvmValueHandle osBuf = EmitAllocateOsMemory(state, totalBytes, prefix);
        LlvmApi.BuildStore(builder, osBuf, bufAddrSlot);
        LlvmApi.BuildStore(builder, one, isOsSlot);
        LlvmApi.BuildBr(builder, contBlock);

        LlvmApi.PositionBuilderAtEnd(builder, contBlock);
        LlvmValueHandle bufAddr = LlvmApi.BuildLoad2(builder, state.I64, bufAddrSlot, prefix + "_addr");
        return (bufAddr, totalBytes, isOsSlot);
    }

    /// <summary>
    /// Releases a head-cache buffer allocated by <see cref="EmitListHeadCacheAlloc"/> when it was
    /// OS-allocated (stack buffers pop with the frame).
    /// </summary>
    private static void EmitListHeadCacheFree(LlvmCodegenState state,
        LlvmValueHandle bufAddr, LlvmValueHandle totalBytes, LlvmValueHandle isOsSlot, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle isOs = LlvmApi.BuildLoad2(builder, state.I64, isOsSlot, prefix + "_isos");
        LlvmValueHandle needsFree = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            isOs, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_needs_free");
        var freeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_free");
        var contBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_free_cont");
        LlvmApi.BuildCondBr(builder, needsFree, freeBlock, contBlock);

        LlvmApi.PositionBuilderAtEnd(builder, freeBlock);
        EmitFreeOsMemory(state, bufAddr, totalBytes, prefix + "_release");
        LlvmApi.BuildBr(builder, contBlock);

        LlvmApi.PositionBuilderAtEnd(builder, contBlock);
    }

    /// <summary>
    /// Copies a list head value according to the specified <paramref name="headCopy"/> kind.
    /// For <see cref="ListHeadCopyKind.Inline"/>, returns the value unchanged.
    /// For <see cref="ListHeadCopyKind.String"/>, copies the string to a fresh allocation.
    /// For <see cref="ListHeadCopyKind.InnerList"/>, deep-copies the inner cons-cell chain
    /// (with inline/copy-type heads) via the same three-phase algorithm.
    /// </summary>
    private static LlvmValueHandle EmitCopyOutListHead(LlvmCodegenState state, LlvmValueHandle headVal, ListHeadCopyKind headCopy, bool runtimeManaged)
    {
        switch (headCopy)
        {
            case ListHeadCopyKind.Inline:
                return headVal;

            case ListHeadCopyKind.String:
                return EmitCopyOutStringValue(state, headVal, runtimeManaged);

            case ListHeadCopyKind.InnerList:
                return EmitCopyOutListFromValue(state, headVal, runtimeManaged);

            default:
                return headVal;
        }
    }

    /// <summary>
    /// Deep-copies a cons-cell chain starting from the given pointer value (not a temp slot).
    /// Uses the same three-phase count/cache/build algorithm as <see cref="EmitCopyOutList"/>
    /// but with inline (copy-type) head values only. Used for inner list elements in
    /// <see cref="ListHeadCopyKind.InnerList"/> copy-out.
    /// </summary>
    private static LlvmValueHandle EmitCopyOutListFromValue(
        LlvmCodegenState state,
        LlvmValueHandle srcPtr,
        bool runtimeManaged = false)
        => EmitCopyOutListCore(state, srcPtr, ListHeadCopyKind.Inline, runtimeManaged, prefix: "copy_inner");

    /// <summary>
    /// Copies a closure ({code, env, packed env_size/result ownership, dropper}) and its environment
    /// out of the arena. If the env pointer is non-nil, allocates a fresh env of
    /// env_size bytes and either invokes its field-aware normalizer (runtime-managed mode) or
    /// memcpy's it, then allocates a fresh closure and stores the new env pointer.
    /// </summary>
    private static LlvmValueHandle EmitCopyOutClosure(
        LlvmCodegenState state,
        int srcTemp,
        bool runtimeManaged,
        bool declinedWhenShared)
    {
        LlvmValueHandle srcPtr = LoadTemp(state, srcTemp);
        if (runtimeManaged)
        {
            EmitUncopiedCaptureCheck(state, srcPtr, declinedWhenShared);
        }

        if (runtimeManaged && state.ClosureCopyTable.Ptr != 0)
        {
            return EmitNestedClosureCopy(state, srcPtr);
        }

        LlvmBuilderHandle builder = state.Target.Builder;

        // Load fields from source closure
        LlvmValueHandle code = LoadMemory(state, srcPtr, 0, "copy_closure_code");
        LlvmValueHandle envPtr = LoadMemory(state, srcPtr, 8, "copy_closure_env");
        LlvmValueHandle packedEnvironmentSize = LoadMemory(state, srcPtr, 16, "copy_closure_env_size");
        LlvmValueHandle envSize = LlvmApi.BuildAnd(builder, packedEnvironmentSize,
            LlvmApi.ConstInt(state.I64, ClosureEnvironmentSizeMask, 0), "copy_closure_env_size_masked");
        LlvmValueHandle sourceRuntimeManaged = LlvmApi.BuildAnd(builder, packedEnvironmentSize,
            LlvmApi.ConstInt(state.I64, ClosureRuntimeManagedBit, 0), "copy_closure_source_runtime_managed");
        LlvmValueHandle sourceIsArena = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, sourceRuntimeManaged,
            LlvmApi.ConstInt(state.I64, 0, 0), "copy_closure_source_is_arena");
        if (runtimeManaged)
        {
            EmitVerifyClosureEnvironmentOwnedWhenCopied(state, packedEnvironmentSize, sourceIsArena);
        }

        // An arena copy of a reference-counted closure shares the captures the original still owns,
        // so it carries no dropper; every other copy inherits the source's (or its normalizer's).
        LlvmValueHandle dropper = runtimeManaged
            ? LoadMemory(state, srcPtr, 24, "copy_closure_dropper")
            : LlvmApi.BuildSelect(builder, sourceIsArena,
                LoadMemory(state, srcPtr, 24, "copy_closure_dropper"),
                LlvmApi.ConstInt(state.I64, 0, 0), "copy_closure_borrowed_dropper");
        LlvmValueHandle newEnvPtr = EmitCopyOutClosureEnvironment(
            state, code, envPtr, envSize, dropper, runtimeManaged, out LlvmValueHandle newDropper);
        LlvmValueHandle closureSize = LlvmApi.ConstInt(state.I64, ClosureSizeBytes, 0);
        LlvmValueHandle newClosure = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, closureSize, "copy_closure_rc")
            : EmitAllocDynamic(state, closureSize);
        LlvmValueHandle newPackedEnvironmentSize = runtimeManaged
            ? LlvmApi.BuildOr(builder, packedEnvironmentSize,
                LlvmApi.ConstInt(state.I64, ClosureRuntimeManagedBit, 0), "copy_closure_env_size_rc")
            : LlvmApi.BuildAnd(builder, packedEnvironmentSize,
                LlvmApi.ConstInt(state.I64, ~ClosureRuntimeManagedBit, 0), "copy_closure_env_size_arena");
        StoreMemory(state, newClosure, 0, code, "copy_closure_store_code");
        StoreMemory(state, newClosure, 8, newEnvPtr, "copy_closure_store_env");
        StoreMemory(state, newClosure, 16, newPackedEnvironmentSize, "copy_closure_store_env_size");
        StoreMemory(state, newClosure, 24, newDropper, "copy_closure_store_dropper");

        return newClosure;
    }

    private static bool EmptyClosureEnvironmentSkipped
        => RuleSwitches.EMPTYENVIRONMENTSKIP;

    private static LlvmValueHandle EmitCopyOutClosureEnvironment(
        LlvmCodegenState state,
        LlvmValueHandle code,
        LlvmValueHandle envPtr,
        LlvmValueHandle envSize,
        LlvmValueHandle dropper,
        bool runtimeManaged,
        out LlvmValueHandle newDropper)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle envSlot = EmitEntryScratchSlot(state, state.I64, "copy_closure_new_env_slot");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), envSlot);
        LlvmValueHandle dropperSlot = EmitEntryScratchSlot(state, state.I64, "copy_closure_new_dropper_slot");
        LlvmApi.BuildStore(builder, dropper, dropperSlot);
        LlvmValueHandle envIsNil = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            envPtr, LlvmApi.ConstInt(state.I64, 0, 0), "copy_closure_env_nil");
        if (EmptyClosureEnvironmentSkipped)
        {
            // An environment every capture was pruned out of is an address with no word behind it:
            // the release of a closure frees no environment of size zero, so none is allocated.
            envIsNil = LlvmApi.BuildOr(builder, envIsNil, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
                envSize, LlvmApi.ConstInt(state.I64, 0, 0), "copy_closure_env_size_zero"), "copy_closure_env_empty");
        }

        LlvmBasicBlockHandle copyBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "copy_closure_env_copy");
        LlvmBasicBlockHandle mergeBlock = LlvmApi.AppendBasicBlockInContext(
            state.Target.Context, state.Function, "copy_closure_env_merge");
        LlvmApi.BuildCondBr(builder, envIsNil, mergeBlock, copyBlock);
        LlvmApi.PositionBuilderAtEnd(builder, copyBlock);
        LlvmValueHandle newEnv = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, envSize, "copy_closure_rc_env")
            : EmitAllocDynamic(state, envSize);
        EmitNormalizeOrCopyClosureEnvironment(
            state, code, envPtr, newEnv, envSize, dropperSlot, runtimeManaged);
        LlvmApi.BuildStore(builder, newEnv, envSlot);
        LlvmApi.BuildBr(builder, mergeBlock);
        LlvmApi.PositionBuilderAtEnd(builder, mergeBlock);
        newDropper = LlvmApi.BuildLoad2(builder, state.I64, dropperSlot, "copy_closure_new_dropper");
        return LlvmApi.BuildLoad2(builder, state.I64, envSlot, "copy_closure_new_env");
    }

    private static void EmitNormalizeOrCopyClosureEnvironment(
        LlvmCodegenState state,
        LlvmValueHandle code,
        LlvmValueHandle source,
        LlvmValueHandle destination,
        LlvmValueHandle size,
        LlvmValueHandle dropperSlot,
        bool runtimeManaged)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        if (!runtimeManaged)
        {
            LlvmValueHandle sourceBytes = LlvmApi.BuildIntToPtr(builder, source, state.I8Ptr, "copy_closure_env_src");
            LlvmValueHandle destinationBytes = LlvmApi.BuildIntToPtr(builder, destination, state.I8Ptr, "copy_closure_env_dest");
            EmitMoveBytes(state, destinationBytes, sourceBytes, size, "copy_closure_env");
            return;
        }

        // One shared helper dispatches on the closure's code to its environment normalizer: a
        // normalizer copies the closures its environment captured, so an inline dispatch chain in
        // every normalizer would grow with the square of the number of normalizers.
        LlvmTypeHandle helperType = LlvmApi.FunctionType(state.I64, [state.I64, state.I64, state.I64, state.I64, state.I64, state.I64]);
        LlvmValueHandle dropper = LlvmApi.BuildLoad2(builder, state.I64, dropperSlot, "copy_closure_incoming_dropper");
        LlvmValueHandle newDropper = LlvmApi.BuildCall2(builder, helperType,
            GetOrEmitClosureEnvironmentNormalizeHelper(state, helperType),
            [code, source, destination, size, dropper, LlvmApi.ConstInt(state.I64, 0, 0)], "copy_closure_normalized_dropper");
        LlvmApi.BuildStore(builder, newDropper, dropperSlot);
    }

    private const string ClosureEnvironmentNormalizeHelperName = "__ashes_closure_env_normalize";

    private static LlvmValueHandle GetOrEmitClosureEnvironmentNormalizeHelper(LlvmCodegenState state, LlvmTypeHandle helperType)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, ClosureEnvironmentNormalizeHelperName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle fn = LlvmApi.AddFunction(state.Target.Module, ClosureEnvironmentNormalizeHelperName, helperType);
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmCodegenState helperState = state with
        {
            Function = fn,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            IsEntry = false,
            ClosureCopyTable = LlvmApi.GetParam(fn, 5),
        };
        LlvmApi.PositionBuilderAtEnd(builder, LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry"));
        EmitClosureEnvironmentNormalizeBody(helperState, helperType,
            LlvmApi.GetParam(fn, 0), LlvmApi.GetParam(fn, 1), LlvmApi.GetParam(fn, 2), LlvmApi.GetParam(fn, 3), LlvmApi.GetParam(fn, 4));
        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        return fn;
    }

    // Calls the environment normalizer of the closure whose code is `code` and returns the dropper
    // it answers; a closure without one has its environment copied word for word and keeps `dropper`.
    // A normalizer that copies several closures is given a table when the caller has none.
    private static void EmitClosureEnvironmentNormalizeBody(
        LlvmCodegenState state,
        LlvmTypeHandle helperType,
        LlvmValueHandle code,
        LlvmValueHandle source,
        LlvmValueHandle destination,
        LlvmValueHandle size,
        LlvmValueHandle dropper)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        const string normalizerSuffix = ClosureNormalizerSuffix;
        LlvmTypeHandle normalizerType = LlvmApi.FunctionType(state.I64, [state.I64, state.I64, state.I64]);
        foreach ((string label, LlvmValueHandle normalizerFunction) in state.LiftedFunctions
            .Where(pair => pair.Key.EndsWith(normalizerSuffix, StringComparison.Ordinal)))
        {
            string closureLabel = label[..^normalizerSuffix.Length];
            if (!state.LiftedFunctions.TryGetValue(closureLabel, out LlvmValueHandle closureFunction))
            {
                continue;
            }

            LlvmBasicBlockHandle normalizeBlock = LlvmApi.AppendBasicBlockInContext(
                state.Target.Context, state.Function, "copy_closure_normalize_env");
            LlvmBasicBlockHandle nextBlock = LlvmApi.AppendBasicBlockInContext(
                state.Target.Context, state.Function, "copy_closure_check_normalizer");
            LlvmValueHandle closureCode = LlvmApi.BuildPtrToInt(builder, closureFunction, state.I64,
                "copy_closure_known_code");
            LlvmValueHandle matches = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
                code, closureCode, "copy_closure_has_normalizer");
            LlvmApi.BuildCondBr(builder, matches, normalizeBlock, nextBlock);
            LlvmApi.PositionBuilderAtEnd(builder, normalizeBlock);
            if (state.Target.SharingClosureNormalizers.Contains(label))
            {
                LlvmBasicBlockHandle sharingBlock = ClosureCopyBlock(state, "start_sharing");
                LlvmBasicBlockHandle tableBlock = ClosureCopyBlock(state, "has_table");
                LlvmApi.BuildCondBr(builder, ClosureCopyIsZero(state, state.ClosureCopyTable, "closure_copy_outermost"), sharingBlock, tableBlock);
                LlvmApi.PositionBuilderAtEnd(builder, sharingBlock);
                LlvmApi.BuildRet(builder, EmitSharingNormalize(state, helperType, [code, source, destination, size, dropper]));
                LlvmApi.PositionBuilderAtEnd(builder, tableBlock);
            }

            LlvmApi.BuildRet(builder, LlvmApi.BuildCall2(builder, normalizerType,
                normalizerFunction,
                [source, destination, state.ClosureCopyTable],
                "copy_closure_normalizer_call"));
            LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        }

        LlvmValueHandle sourceBytes = LlvmApi.BuildIntToPtr(builder, source, state.I8Ptr, "copy_closure_env_src");
        LlvmValueHandle destinationBytes = LlvmApi.BuildIntToPtr(builder, destination, state.I8Ptr, "copy_closure_env_dest");
        EmitMoveBytes(state, destinationBytes, sourceBytes, size, "copy_closure_env");
        LlvmApi.BuildRet(builder, dropper);
    }

    /// <summary>
    /// TCO-specific: copies a single cons cell (16 bytes) out of the arena and
    /// copies or deep-copies the head value according to <paramref name="headCopy"/>.
    /// <para>
    /// In TCO loops, only the top cons cell (created in the current iteration) is above
    /// the arena watermark. The tail pointer references pre-watermark memory from previous
    /// iterations and is preserved unchanged.
    /// </para>
    /// <para>
    /// For nil source pointers (empty list), returns 0 immediately.
    /// </para>
    /// </summary>
    private static LlvmValueHandle EmitCopyOutTcoListCell(LlvmCodegenState state, int srcTemp, ListHeadCopyKind headCopy)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle srcPtr = LoadTemp(state, srcTemp);
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle cellSize = LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.List.FixedAllocationSizeBytes, 0);

        // Nil guard: empty list → return 0.
        LlvmValueHandle isNil = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            srcPtr, zero, "tco_cell_nil_check");
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "tco_cell_result_slot");
        LlvmApi.BuildStore(builder, zero, resultSlot);
        var copyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "tco_cell_copy");
        var mergeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "tco_cell_merge");
        LlvmApi.BuildCondBr(builder, isNil, mergeBlock, copyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, copyBlock);

        // Read head and tail from the source cell.
        LlvmValueHandle oldHead = LoadListHead(state, srcPtr, "tco_cell_old_head");
        LlvmValueHandle oldTail = LoadListTail(state, srcPtr, "tco_cell_old_tail");

        // Copy the head value according to the element type.
        // CopyOutTcoListCell is only emitted for String or InnerList heads;
        // Inline heads use CopyOutArena(16) instead, so Inline here is a bug.
        LlvmValueHandle newHead = headCopy switch
        {
            ListHeadCopyKind.String => EmitCopyOutStringValue(state, oldHead),
            ListHeadCopyKind.InnerList => EmitCopyOutListFromValue(state, oldHead),
            _ => throw new InvalidOperationException(
                $"CopyOutTcoListCell should not be emitted with HeadCopy={headCopy}; " +
                "Inline heads use CopyOutArena(16) instead."),
        };

        // Allocate new 16-byte cons cell and populate.
        LlvmValueHandle newCell = EmitAllocDynamic(state, cellSize);
        StoreListHead(state, newCell, newHead, "tco_cell_store_head");
        StoreListTail(state, newCell, oldTail, "tco_cell_store_tail");
        LlvmApi.BuildStore(builder, newCell, resultSlot);
        LlvmApi.BuildBr(builder, mergeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, mergeBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "tco_cell_result");
    }

    /// <summary>
    /// Frees an OS memory chunk previously allocated by <see cref="EmitAllocateOsMemory"/>.
    /// Linux: <c>munmap(ptr, size)</c> — syscall 11 (x86-64) / 215 (AArch64).
    /// Windows: <c>VirtualFree(ptr, 0, MEM_RELEASE)</c> — <c>dwSize</c> must be 0
    ///   for <c>MEM_RELEASE</c>.
    /// </summary>
    private static void EmitFreeOsMemory(LlvmCodegenState state, LlvmValueHandle basePtr, long sizeBytes, string prefix)
        => EmitFreeOsMemory(state, basePtr, LlvmApi.ConstInt(state.I64, (ulong)sizeBytes, 0), prefix);

    private static void EmitFreeOsMemory(LlvmCodegenState state, LlvmValueHandle basePtr, LlvmValueHandle sizeBytes, string prefix)
    {
        if (HasReferenceCountedRegion(state))
        {
            EmitReleaseOsMapping(state, basePtr, sizeBytes, prefix);
        }
        else
        {
            EmitWindowsVirtualFree(state, basePtr, LlvmApi.ConstInt(state.I64, 0, 0), WindowsMemRelease, prefix);
        }
    }

    /// <summary>
    /// Checks if the OS memory allocation succeeded. On Linux raw syscalls report failures as
    /// negative errno values in the range [-4095, -1]; on Windows VirtualAlloc returns NULL (0).
    /// Panics with a diagnostic message if the allocation failed.
    /// </summary>
    private static void EmitHeapChunkInitCheck(LlvmCodegenState state, LlvmValueHandle chunkBase)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle failed;

        if (IsLinuxFlavor(state.Flavor))
        {
            LlvmValueHandle linuxErrnoMin = LlvmApi.ConstInt(state.I64, unchecked((ulong)(-4095L)), 1);
            LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 1);
            LlvmValueHandle isErrnoMinOrAbove = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sge, chunkBase, linuxErrnoMin, "mmap_errno_min_or_above");
            LlvmValueHandle isNegative = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Slt, chunkBase, zero, "mmap_negative");
            failed = LlvmApi.BuildAnd(builder, isErrnoMinOrAbove, isNegative, "mmap_failed");
        }
        else
        {
            LlvmValueHandle failValue = LlvmApi.ConstInt(state.I64, 0, 0); // NULL
            failed = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, chunkBase, failValue, "virtualalloc_failed");
        }
        var failBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "heap_alloc_fail");
        var okBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "heap_alloc_ok");
        LlvmApi.BuildCondBr(builder, failed, failBlock, okBlock);

        LlvmApi.PositionBuilderAtEnd(builder, failBlock);
        EmitHeapAllocFailedPanic(state);

        LlvmApi.PositionBuilderAtEnd(builder, okBlock);
    }

    /// <summary>Applies a unary LLVM math intrinsic (e.g. <c>llvm.sqrt.f64</c>) to an f64 value,
    /// declaring the intrinsic in the module on first use. Backs the Ashes.Number.Math Float unary
    /// primitives (sqrt/floor/ceil/round/trunc).</summary>
    private static LlvmValueHandle EmitFloatUnaryIntrinsic(LlvmCodegenState state, LlvmValueHandle value, string intrinsicName)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle fnTy = LlvmApi.FunctionType(state.F64, [state.F64]);
        LlvmValueHandle fn = LlvmApi.GetNamedFunction(state.Target.Module, intrinsicName);
        if (fn.Ptr == 0)
        {
            fn = LlvmApi.AddFunction(state.Target.Module, intrinsicName, fnTy);
        }

        return LlvmApi.BuildCall2(builder, fnTy, fn, [value], $"{intrinsicName.Replace('.', '_')}_call");
    }

    /// <summary>Calls an openlibm transcendental symbol (e.g. <c>sin</c>, <c>pow</c>). All arguments
    /// and the result are f64. The function is declared in the module on first use; its body comes
    /// from the openlibm bitcode linked into the module when the program uses the math runtime.</summary>
    private static LlvmValueHandle EmitCallLibm(LlvmCodegenState state, string symbol, IReadOnlyList<int> args)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        Span<LlvmTypeHandle> paramTypes = stackalloc LlvmTypeHandle[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            paramTypes[i] = state.F64;
        }

        LlvmTypeHandle fnTy = LlvmApi.FunctionType(state.F64, paramTypes);
        LlvmValueHandle fn = LlvmApi.GetNamedFunction(state.Target.Module, symbol);
        if (fn.Ptr == 0)
        {
            fn = LlvmApi.AddFunction(state.Target.Module, symbol, fnTy);
        }

        var argValues = new LlvmValueHandle[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            argValues[i] = LoadTempAsFloat(state, args[i]);
        }

        return LlvmApi.BuildCall2(builder, fnTy, fn, argValues, $"libm_{symbol}");
    }

    /// <summary>Saves the current stack pointer (llvm.stacksave) into a local slot at a TCO loop header.</summary>
    private static bool EmitSaveStackPointer(LlvmCodegenState state, int slot)
    {
        LlvmValueHandle saveFn = LlvmApi.GetNamedFunction(state.Target.Module, "llvm.stacksave.p0");
        LlvmTypeHandle saveTy = LlvmApi.FunctionType(state.I8Ptr, []);
        if (saveFn.Ptr == 0)
        {
            saveFn = LlvmApi.AddFunction(state.Target.Module, "llvm.stacksave.p0", saveTy);
        }

        LlvmValueHandle sp = LlvmApi.BuildCall2(state.Target.Builder, saveTy, saveFn, [], "stacksave");
        LlvmValueHandle spInt = LlvmApi.BuildPtrToInt(state.Target.Builder, sp, state.I64, "stacksave_i64");
        LlvmApi.BuildStore(state.Target.Builder, spInt, state.LocalSlots[slot]);
        return false;
    }

    /// <summary>Restores the stack pointer (llvm.stackrestore) from a slot at a TCO back-edge, freeing the
    /// loop body's per-iteration dynamic stack allocations.</summary>
    private static bool EmitRestoreStackPointer(LlvmCodegenState state, int slot)
    {
        LlvmValueHandle restoreFn = LlvmApi.GetNamedFunction(state.Target.Module, "llvm.stackrestore.p0");
        LlvmTypeHandle restoreTy = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I8Ptr]);
        if (restoreFn.Ptr == 0)
        {
            restoreFn = LlvmApi.AddFunction(state.Target.Module, "llvm.stackrestore.p0", restoreTy);
        }

        LlvmValueHandle spInt = LlvmApi.BuildLoad2(state.Target.Builder, state.I64, state.LocalSlots[slot], "stackrestore_i64");
        LlvmValueHandle sp = LlvmApi.BuildIntToPtr(state.Target.Builder, spInt, state.I8Ptr, "stackrestore_ptr");
        LlvmApi.BuildCall2(state.Target.Builder, restoreTy, restoreFn, [sp], "");
        return false;
    }

    /// <summary>
    /// Allocates memory from the OS.
    /// Linux: mmap(NULL, size, PROT_READ|PROT_WRITE, MAP_PRIVATE|MAP_ANONYMOUS, -1, 0)
    /// Windows: VirtualAlloc(NULL, size, MEM_COMMIT|MEM_RESERVE, PAGE_READWRITE)
    /// Returns the base address as an i64.
    /// </summary>
    private static LlvmValueHandle EmitAllocateOsMemory(LlvmCodegenState state, LlvmValueHandle sizeBytes, string prefix)
    {
        if (IsLinuxFlavor(state.Flavor))
        {
            return EmitLinuxMmap(state, sizeBytes, prefix);
        }

        return EmitWindowsVirtualAlloc(state, LlvmApi.ConstInt(state.I64, 0, 0), sizeBytes,
            WindowsMemCommit | WindowsMemReserve, WindowsPageReadWrite, prefix);
    }

    private static LlvmValueHandle EmitLinuxMmap(LlvmCodegenState state, LlvmValueHandle sizeBytes, string prefix)
    {
        // mmap(addr=NULL, length, prot=PROT_READ|PROT_WRITE, flags=MAP_PRIVATE|MAP_ANONYMOUS, fd=-1, offset=0)
        const long protReadWrite = 0x1 | 0x2;       // PROT_READ | PROT_WRITE
        const long mapPrivateAnon = 0x02 | 0x20;     // MAP_PRIVATE | MAP_ANONYMOUS
        return EmitLinuxSyscall6(state, SyscallMmap,
            LlvmApi.ConstInt(state.I64, 0, 0),                          // addr = NULL
            sizeBytes,                                                    // length
            LlvmApi.ConstInt(state.I64, (ulong)protReadWrite, 0),        // prot
            LlvmApi.ConstInt(state.I64, (ulong)mapPrivateAnon, 0),       // flags
            LlvmApi.ConstInt(state.I64, unchecked((ulong)(-1L)), 1),     // fd = -1
            LlvmApi.ConstInt(state.I64, 0, 0),                           // offset = 0
            prefix + "_mmap");
    }

    private const uint WindowsMemCommit = 0x1000;
    private const uint WindowsMemReserve = 0x2000;
    private const uint WindowsMemDecommit = 0x4000;
    private const uint WindowsMemRelease = 0x8000;
    private const uint WindowsPageNoAccess = 0x01;
    private const uint WindowsPageReadWrite = 0x04;

    /// <summary>
    /// <c>VirtualFree(address, size, freeType)</c>. <c>MEM_RELEASE</c> requires a size of 0 and gives
    /// back the whole reservation the address begins; <c>MEM_DECOMMIT</c> gives back the pages the
    /// size covers and keeps their addresses reserved.
    /// </summary>
    private static void EmitWindowsVirtualFree(LlvmCodegenState state, LlvmValueHandle address, LlvmValueHandle sizeBytes, uint freeType, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle virtualFreeType = LlvmApi.FunctionType(state.I32, [state.I64, state.I64, state.I32]);
        LlvmValueHandle virtualFreePtr = LlvmApi.BuildLoad2(builder,
            LlvmApi.PointerTypeInContext(state.Target.Context, 0),
            state.WindowsVirtualFreeImport,
            prefix + "_vf_ptr");
        LlvmApi.BuildCall2(builder, virtualFreeType, virtualFreePtr,
            [address, sizeBytes, LlvmApi.ConstInt(state.I32, freeType, 0)], prefix + "_vf_call");
    }

    /// <summary>
    /// <c>VirtualAlloc(address, size, allocationType, protect)</c>; address 0 lets the system choose.
    /// Committed memory is zero.
    /// </summary>
    private static LlvmValueHandle EmitWindowsVirtualAlloc(
        LlvmCodegenState state,
        LlvmValueHandle address,
        LlvmValueHandle sizeBytes,
        uint allocationType,
        uint protect,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle virtualAllocType = LlvmApi.FunctionType(state.I64, [state.I64, state.I64, state.I32, state.I32]);
        LlvmValueHandle virtualAllocPtr = LlvmApi.BuildLoad2(builder,
            LlvmApi.PointerTypeInContext(state.Target.Context, 0),
            state.WindowsVirtualAllocImport,
            prefix + "_va_ptr");
        return LlvmApi.BuildCall2(builder,
            virtualAllocType,
            virtualAllocPtr,
            [
                address,
                NormalizeToI64(state, sizeBytes),
                LlvmApi.ConstInt(state.I32, allocationType, 0),
                LlvmApi.ConstInt(state.I32, protect, 0)
            ],
            prefix + "_va_call");
    }

    private static LlvmValueHandle EmitStringToCString(LlvmCodegenState state, LlvmValueHandle stringRef, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle len = LoadStringLength(state, stringRef, prefix + "_len");
        LlvmValueHandle cstrRef = EmitAllocDynamic(state, LlvmApi.BuildAdd(builder, len, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_size"));
        LlvmValueHandle destPtr = LlvmApi.BuildIntToPtr(builder, cstrRef, state.I8Ptr, prefix + "_dest");
        EmitCopyBytes(state, destPtr, GetStringBytesPointer(state, stringRef, prefix + "_src"), len, prefix + "_copy");
        LlvmValueHandle terminatorPtr = LlvmApi.BuildGEP2(builder, state.I8, destPtr, [len], prefix + "_nul_ptr");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I8, 0, 0), terminatorPtr);
        return destPtr;
    }

    private static LlvmValueHandle EmitUnitValue(LlvmCodegenState state)
    {
        return EmitAllocAdt(state, 0, 0);
    }

    private static LlvmValueHandle EmitResultOk(LlvmCodegenState state, LlvmValueHandle value, bool runtimeManaged = false)
    {
        LlvmValueHandle result = EmitAllocAdt(state, 0, 1, runtimeManaged);
        StoreAdtField(state, result, 0, value, "result_ok_value");
        return result;
    }

    private static LlvmValueHandle EmitResultError(LlvmCodegenState state, LlvmValueHandle errorStringRef, bool runtimeManaged = false)
    {
        LlvmValueHandle result = EmitAllocAdt(state, 1, 1, runtimeManaged);
        StoreAdtField(state, result, 0, errorStringRef, "result_error_value");
        return result;
    }

    /// <summary>
    /// Emit a string literal as a read-only global constant in the .rodata section. The global has
    /// layout { i64 immortalRefCount, i64 unusedAllocSize, i64 length, [N x i8] data } — a genuine
    /// (but never-written) RcHeader immediately followed by the runtime string representation, so no
    /// heap allocation is needed but the value pointer this returns (past the header) is still safe
    /// to pass anywhere an ordinary runtime-managed Str is expected. Since Ashes strings are
    /// immutable, sharing one global across identical literals is always safe. The header's refcount
    /// word is the RuntimeRcImmortalSentinel value, not a real count: a value extracted straight from
    /// a literal (e.g. a constructor name pulled off an AST node with no intervening materialization)
    /// can flow into an ordinary RcDup/RcDrop, and those recognize the sentinel and no-op rather than
    /// incrementing/decrementing a count that was never allocated.
    /// </summary>
    private static LlvmValueHandle EmitHeapStringLiteral(LlvmCodegenState state, string value)
    {
        // Compile-time string-literal interning: identical literal values share a single
        // module-level `.rodata` global (built lazily on first use). The per-use arithmetic is
        // still emitted at the current builder position — it is constant-foldable and folds away.
        LlvmValueHandle global = state.Target.GetOrAddStringLiteralGlobal(value, () =>
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(value);

            // Build the constant initializer: { i64 immortalRefCount, i64 unusedAllocSize, i64 len, [N x i8] data }
            LlvmTypeHandle arrayType = LlvmApi.ArrayType2(state.I8, (ulong)utf8.Length);

            var byteElements = new LlvmValueHandle[utf8.Length];
            for (int i = 0; i < utf8.Length; i++)
            {
                byteElements[i] = LlvmApi.ConstInt(state.I8, utf8[i], 0);
            }

            LlvmValueHandle constRefCount = LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0);
            LlvmValueHandle constAllocSize = LlvmApi.ConstInt(state.I64, 0, 0);
            LlvmValueHandle constLen = LlvmApi.ConstInt(state.I64, (ulong)utf8.Length, 0);
            LlvmValueHandle constData = LlvmApi.ConstArray2(state.I8, byteElements);
            LlvmValueHandle constStruct = LlvmApi.ConstStructInContext(
                state.Target.Context, [constRefCount, constAllocSize, constLen, constData]);

            LlvmTypeHandle structType = LlvmApi.StructTypeInContext(
                state.Target.Context, [state.I64, state.I64, state.I64, arrayType]);

            LlvmValueHandle created = LlvmApi.AddGlobal(state.Target.Module, structType, GlobalConstantName("str_lit", utf8));
            LlvmApi.SetInitializer(created, constStruct);
            LlvmApi.SetLinkage(created, LlvmLinkage.Internal);
            LlvmApi.SetGlobalConstant(created, 1);
            LlvmApi.SetUnnamedAddr(created, 1); // LocalUnnamedAddr — enable merging
            return created;
        });

        LlvmValueHandle globalAddress = LlvmApi.BuildPtrToInt(state.Target.Builder, global, state.I64, "str_lit_addr");
        return LlvmApi.BuildAdd(state.Target.Builder, globalAddress,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "str_lit_ref");
    }

    private static LlvmValueHandle EmitHeapStringFromBytes(LlvmCodegenState state, IReadOnlyList<byte> bytes, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle len = LlvmApi.ConstInt(state.I64, (ulong)bytes.Count, 0);
        LlvmValueHandle stringRef = EmitArenaValueAllocDynamic(state, LlvmApi.BuildAdd(builder, len, LlvmApi.ConstInt(state.I64, 8, 0), prefix + "_size"));
        StoreMemory(state, stringRef, 0, len, prefix + "_len");

        if (bytes.Count > 0)
        {
            LlvmValueHandle destPtr = GetStringBytesPointer(state, stringRef, prefix + "_bytes");
            LlvmValueHandle srcPtr = CreateGlobalConstantBytes(state, bytes, prefix);
            LlvmApi.BuildMemCpy(builder, destPtr, 1, srcPtr, 1, len);
        }

        return stringRef;
    }

    // The address of a Str's or Bytes' bytes as a word (GetStringBytesPointer gives the pointer). A
    // value the program passed in may be a view of another text's bytes (the tail
    // `Ashes.Text.uncons` returns), and a view's bytes are behind its pointer, so no reader adds the
    // header size itself.
    private static LlvmValueHandle GetTextBytesAddress(LlvmCodegenState state, LlvmValueHandle textRef, string name)
    {
        return LlvmApi.BuildPtrToInt(state.Target.Builder, GetStringBytesPointer(state, textRef, name + "_ptr"), state.I64, name);
    }

    private static LlvmValueHandle EmitValidateUtf8(LlvmCodegenState state, LlvmValueHandle bytesPtr, LlvmValueHandle len, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_index");
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_result");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), resultSlot);

        var loopBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_loop");
        var asciiBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_ascii");
        var twoBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_two");
        var threeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_three");
        var e0Block = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_e0");
        var edBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_ed");
        var f0Block = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_f0");
        var fourBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_four");
        var f4Block = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_f4");
        var validBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_valid");
        var invalidBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_invalid");
        var continueBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_continue");

        LlvmApi.BuildBr(builder, loopBlock);

        LlvmValueHandle index = EmitValidateUtf8LoopHead(state, bytesPtr, len, indexSlot, loopBlock, asciiBlock, validBlock, out LlvmValueHandle firstByte64, prefix);
        EmitValidateUtf8ClassifyNonAscii(state, firstByte64, twoBlock, threeBlock, e0Block, edBlock, f0Block, fourBlock, f4Block, invalidBlock, prefix);

        LlvmApi.PositionBuilderAtEnd(builder, asciiBlock);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_ascii_next"), indexSlot);
        LlvmApi.BuildBr(builder, loopBlock);

        EmitUtf8SequenceValidation(state, bytesPtr, len, indexSlot, 2, 0x80, 0xBF, prefix + "_two", twoBlock, loopBlock, invalidBlock);
        EmitUtf8SequenceValidation(state, bytesPtr, len, indexSlot, 3, 0x80, 0xBF, prefix + "_three", threeBlock, loopBlock, invalidBlock);
        EmitUtf8SequenceValidation(state, bytesPtr, len, indexSlot, 3, 0xA0, 0xBF, prefix + "_e0", e0Block, loopBlock, invalidBlock);
        EmitUtf8SequenceValidation(state, bytesPtr, len, indexSlot, 3, 0x80, 0x9F, prefix + "_ed", edBlock, loopBlock, invalidBlock);
        EmitUtf8SequenceValidation(state, bytesPtr, len, indexSlot, 4, 0x90, 0xBF, prefix + "_f0", f0Block, loopBlock, invalidBlock);
        EmitUtf8SequenceValidation(state, bytesPtr, len, indexSlot, 4, 0x80, 0xBF, prefix + "_four", fourBlock, loopBlock, invalidBlock);
        EmitUtf8SequenceValidation(state, bytesPtr, len, indexSlot, 4, 0x80, 0x8F, prefix + "_f4", f4Block, loopBlock, invalidBlock);

        LlvmApi.PositionBuilderAtEnd(builder, validBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 1, 0), resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, invalidBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), resultSlot);
        LlvmApi.BuildBr(builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, continueBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, prefix + "_result_value");
    }

    /// <summary>
    /// Loop head of <see cref="EmitValidateUtf8"/>: checks for end-of-input, loads the lead byte,
    /// and branches ASCII/non-ASCII. Leaves the builder in the non-ASCII block and returns the
    /// current index (which dominates the ASCII block) plus the zero-extended lead byte.
    /// </summary>
    private static LlvmValueHandle EmitValidateUtf8LoopHead(
        LlvmCodegenState state,
        LlvmValueHandle bytesPtr,
        LlvmValueHandle len,
        LlvmValueHandle indexSlot,
        LlvmBasicBlockHandle loopBlock,
        LlvmBasicBlockHandle asciiBlock,
        LlvmBasicBlockHandle validBlock,
        out LlvmValueHandle firstByte64,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmApi.PositionBuilderAtEnd(builder, loopBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_index_value");
        LlvmValueHandle done = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, index, len, prefix + "_done");
        var inspectBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_inspect");
        LlvmApi.BuildCondBr(builder, done, validBlock, inspectBlock);

        LlvmApi.PositionBuilderAtEnd(builder, inspectBlock);
        LlvmValueHandle firstByte = LoadByteAt(state, bytesPtr, index, prefix + "_byte0");
        firstByte64 = LlvmApi.BuildZExt(builder, firstByte, state.I64, prefix + "_byte0_i64");
        LlvmValueHandle isAscii = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, firstByte64, LlvmApi.ConstInt(state.I64, 0x80, 0), prefix + "_is_ascii");
        var nonAsciiBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_non_ascii");
        LlvmApi.BuildCondBr(builder, isAscii, asciiBlock, nonAsciiBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nonAsciiBlock);
        return index;
    }

    /// <summary>
    /// Lead-byte classification chain of <see cref="EmitValidateUtf8"/>: dispatches a non-ASCII
    /// lead byte to the matching sequence-validation block (or the invalid block). The builder
    /// must be positioned in the non-ASCII block on entry.
    /// </summary>
    private static void EmitValidateUtf8ClassifyNonAscii(
        LlvmCodegenState state,
        LlvmValueHandle firstByte64,
        LlvmBasicBlockHandle twoBlock,
        LlvmBasicBlockHandle threeBlock,
        LlvmBasicBlockHandle e0Block,
        LlvmBasicBlockHandle edBlock,
        LlvmBasicBlockHandle f0Block,
        LlvmBasicBlockHandle fourBlock,
        LlvmBasicBlockHandle f4Block,
        LlvmBasicBlockHandle invalidBlock,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle ltC2 = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, firstByte64, LlvmApi.ConstInt(state.I64, 0xC2, 0), prefix + "_lt_c2");
        var geC2Block = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_ge_c2");
        LlvmApi.BuildCondBr(builder, ltC2, invalidBlock, geC2Block);

        LlvmApi.PositionBuilderAtEnd(builder, geC2Block);
        LlvmValueHandle leDf = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, firstByte64, LlvmApi.ConstInt(state.I64, 0xDF, 0), prefix + "_le_df");
        var gtDfBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_gt_df");
        LlvmApi.BuildCondBr(builder, leDf, twoBlock, gtDfBlock);

        LlvmApi.PositionBuilderAtEnd(builder, gtDfBlock);
        LlvmValueHandle isE0 = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, firstByte64, LlvmApi.ConstInt(state.I64, 0xE0, 0), prefix + "_is_e0");
        var afterE0Block = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_after_e0");
        LlvmApi.BuildCondBr(builder, isE0, e0Block, afterE0Block);

        LlvmApi.PositionBuilderAtEnd(builder, afterE0Block);
        LlvmValueHandle leEc = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, firstByte64, LlvmApi.ConstInt(state.I64, 0xEC, 0), prefix + "_le_ec");
        var afterEcBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_after_ec");
        LlvmApi.BuildCondBr(builder, leEc, threeBlock, afterEcBlock);

        LlvmApi.PositionBuilderAtEnd(builder, afterEcBlock);
        LlvmValueHandle isEd = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, firstByte64, LlvmApi.ConstInt(state.I64, 0xED, 0), prefix + "_is_ed");
        var afterEdBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_after_ed");
        LlvmApi.BuildCondBr(builder, isEd, edBlock, afterEdBlock);

        LlvmApi.PositionBuilderAtEnd(builder, afterEdBlock);
        LlvmValueHandle leEf = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, firstByte64, LlvmApi.ConstInt(state.I64, 0xEF, 0), prefix + "_le_ef");
        var afterEfBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_after_ef");
        LlvmApi.BuildCondBr(builder, leEf, threeBlock, afterEfBlock);

        LlvmApi.PositionBuilderAtEnd(builder, afterEfBlock);
        LlvmValueHandle isF0 = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, firstByte64, LlvmApi.ConstInt(state.I64, 0xF0, 0), prefix + "_is_f0");
        var afterF0Block = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_after_f0");
        LlvmApi.BuildCondBr(builder, isF0, f0Block, afterF0Block);

        LlvmApi.PositionBuilderAtEnd(builder, afterF0Block);
        LlvmValueHandle leF3 = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, firstByte64, LlvmApi.ConstInt(state.I64, 0xF3, 0), prefix + "_le_f3");
        var afterF3Block = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_after_f3");
        LlvmApi.BuildCondBr(builder, leF3, fourBlock, afterF3Block);

        LlvmApi.PositionBuilderAtEnd(builder, afterF3Block);
        LlvmValueHandle isF4 = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, firstByte64, LlvmApi.ConstInt(state.I64, 0xF4, 0), prefix + "_is_f4");
        LlvmApi.BuildCondBr(builder, isF4, f4Block, invalidBlock);
    }

    private static void EmitUtf8SequenceValidation(
        LlvmCodegenState state,
        LlvmValueHandle bytesPtr,
        LlvmValueHandle len,
        LlvmValueHandle indexSlot,
        int sequenceLength,
        int secondByteMin,
        int secondByteMax,
        string prefix,
        LlvmBasicBlockHandle entryBlock,
        LlvmBasicBlockHandle successBlock,
        LlvmBasicBlockHandle invalidBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmApi.PositionBuilderAtEnd(builder, entryBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_index_value");
        LlvmValueHandle remaining = LlvmApi.BuildSub(builder, len, index, prefix + "_remaining");
        LlvmValueHandle enoughBytes = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge, remaining, LlvmApi.ConstInt(state.I64, (ulong)sequenceLength, 0), prefix + "_enough");
        var bodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_body");
        LlvmApi.BuildCondBr(builder, enoughBytes, bodyBlock, invalidBlock);

        LlvmApi.PositionBuilderAtEnd(builder, bodyBlock);
        LlvmValueHandle secondByte = LoadByteAt(state, bytesPtr, LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_second_index"), prefix + "_second_byte");
        LlvmValueHandle secondByte64 = LlvmApi.BuildZExt(builder, secondByte, state.I64, prefix + "_second_i64");
        LlvmValueHandle secondInRange = BuildByteRangeCheck(state, secondByte64, secondByteMin, secondByteMax, prefix + "_second_range");
        LlvmBasicBlockHandle nextBlock = bodyBlock;
        for (int offset = 2; offset < sequenceLength; offset++)
        {
            var checkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_cont_" + offset);
            LlvmApi.BuildCondBr(builder, secondInRange, checkBlock, invalidBlock);
            LlvmApi.PositionBuilderAtEnd(builder, checkBlock);
            nextBlock = checkBlock;
            LlvmValueHandle extraByte = LoadByteAt(state, bytesPtr, LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, (ulong)offset, 0), prefix + "_idx_" + offset), prefix + "_byte_" + offset);
            LlvmValueHandle extraByte64 = LlvmApi.BuildZExt(builder, extraByte, state.I64, prefix + "_byte_i64_" + offset);
            LlvmValueHandle extraInRange = BuildByteRangeCheck(state, extraByte64, 0x80, 0xBF, prefix + "_range_" + offset);
            secondInRange = extraInRange;
        }

        LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        LlvmBasicBlockHandle advanceBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_advance");
        LlvmApi.BuildCondBr(builder, secondInRange, advanceBlock, invalidBlock);
        LlvmApi.PositionBuilderAtEnd(builder, advanceBlock);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, (ulong)sequenceLength, 0), prefix + "_next"), indexSlot);
        LlvmApi.BuildBr(builder, successBlock);
    }

    private static LlvmValueHandle BuildByteRangeCheck(LlvmCodegenState state, LlvmValueHandle byteValue, int minInclusive, int maxInclusive, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle geMin = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge, byteValue, LlvmApi.ConstInt(state.I64, (ulong)minInclusive, 0), prefix + "_ge_min");
        LlvmValueHandle leMax = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, byteValue, LlvmApi.ConstInt(state.I64, (ulong)maxInclusive, 0), prefix + "_le_max");
        return LlvmApi.BuildAnd(builder, geMin, leMax, prefix + "_in_range");
    }

    private static LlvmValueHandle LoadByteAt(LlvmCodegenState state, LlvmValueHandle bytesPtr, LlvmValueHandle index, string name)
    {
        LlvmValueHandle bytePtr = LlvmApi.BuildGEP2(state.Target.Builder, state.I8, bytesPtr, [index], name + "_ptr");
        return LlvmApi.BuildLoad2(state.Target.Builder, state.I8, bytePtr, name);
    }

    private static LlvmValueHandle EmitNonNegativeIntToString(LlvmCodegenState state, LlvmValueHandle value, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle bufferType = LlvmApi.ArrayType2(state.I8, 32);
        LlvmValueHandle buffer = EmitEntryScratchSlot(state, bufferType, prefix + "_buffer");
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_index");
        LlvmValueHandle workSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_work");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmApi.BuildStore(builder, value, workSlot);

        var zeroBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_zero");
        var loopCheckBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_loop_check");
        var loopBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_loop_body");
        var finishBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_finish");
        LlvmValueHandle isZero = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, value, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_is_zero");
        LlvmApi.BuildCondBr(builder, isZero, zeroBlock, loopCheckBlock);

        LlvmApi.PositionBuilderAtEnd(builder, zeroBlock);
        StoreBufferByte(state, buffer, LlvmApi.ConstInt(state.I64, 31, 0), (byte)'0');
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 1, 0), indexSlot);
        LlvmApi.BuildBr(builder, finishBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopCheckBlock);
        LlvmValueHandle work = LlvmApi.BuildLoad2(builder, state.I64, workSlot, prefix + "_work_value");
        LlvmValueHandle done = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, work, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_done");
        LlvmApi.BuildCondBr(builder, done, finishBlock, loopBodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBodyBlock);
        LlvmValueHandle digit = LlvmApi.BuildURem(builder, work, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_digit");
        LlvmApi.BuildStore(builder, LlvmApi.BuildUDiv(builder, work, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_next_work"), workSlot);
        LlvmValueHandle idx = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_idx_value");
        StoreBufferByte(state, buffer, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 31, 0), idx, prefix + "_write_idx"), LlvmApi.BuildAdd(builder, digit, LlvmApi.ConstInt(state.I64, (byte)'0', 0), prefix + "_ascii"));
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, idx, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_idx_next"), indexSlot);
        LlvmApi.BuildBr(builder, loopCheckBlock);

        LlvmApi.PositionBuilderAtEnd(builder, finishBlock);
        LlvmValueHandle count = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_count");
        LlvmValueHandle startIndex = LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 32, 0), count, prefix + "_start_index");
        LlvmValueHandle startPtr = GetArrayElementPointer(state, bufferType, buffer, startIndex, prefix + "_start_ptr");
        return EmitHeapStringSliceFromBytesPointer(state, startPtr, count, prefix + "_string");
    }

    private static LlvmValueHandle EmitSignedIntToString(
        LlvmCodegenState state,
        LlvmValueHandle value,
        string prefix,
        bool runtimeManaged = false)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle bufferType = LlvmApi.ArrayType2(state.I8, 32);
        LlvmValueHandle buffer = EmitEntryScratchSlot(state, bufferType, prefix + "_buffer");
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_index");
        LlvmValueHandle workSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_work");
        LlvmValueHandle negativeSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_negative");
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle isNegative = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Slt, value, zero, prefix + "_is_negative");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildZExt(builder, isNegative, state.I64, prefix + "_negative_i64"), negativeSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildSelect(builder, isNegative, LlvmApi.BuildSub(builder, zero, value, prefix + "_magnitude_neg"), value, prefix + "_magnitude"), workSlot);

        var zeroBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_zero");
        var loopCheckBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_loop_check");
        var loopBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_loop_body");
        var maybeSignBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_maybe_sign");
        var signBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_sign");
        var finishBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_finish");

        LlvmValueHandle isZero = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, value, zero, prefix + "_is_zero");
        LlvmApi.BuildCondBr(builder, isZero, zeroBlock, loopCheckBlock);

        LlvmApi.PositionBuilderAtEnd(builder, zeroBlock);
        StoreBufferByte(state, buffer, LlvmApi.ConstInt(state.I64, 31, 0), (byte)'0');
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 1, 0), indexSlot);
        LlvmApi.BuildBr(builder, finishBlock);

        EmitSignedIntToStringDigits(state, buffer, workSlot, indexSlot, loopCheckBlock, loopBodyBlock, maybeSignBlock, prefix);
        EmitSignedIntToStringSign(state, buffer, indexSlot, negativeSlot, maybeSignBlock, signBlock, finishBlock, prefix);

        LlvmApi.PositionBuilderAtEnd(builder, finishBlock);
        LlvmValueHandle count = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_count");
        LlvmValueHandle startIndex = LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 32, 0), count, prefix + "_start_index");
        LlvmValueHandle startPtr = GetArrayElementPointer(state, bufferType, buffer, startIndex, prefix + "_start_ptr");
        return EmitHeapStringSliceFromBytesPointer(state, startPtr, count, prefix + "_string", runtimeManaged);
    }

    /// <summary>Digit loop of <see cref="EmitSignedIntToString"/>: writes the magnitude's decimal digits back-to-front.</summary>
    private static void EmitSignedIntToStringDigits(LlvmCodegenState state, LlvmValueHandle buffer, LlvmValueHandle workSlot, LlvmValueHandle indexSlot, LlvmBasicBlockHandle loopCheckBlock, LlvmBasicBlockHandle loopBodyBlock, LlvmBasicBlockHandle maybeSignBlock, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);

        LlvmApi.PositionBuilderAtEnd(builder, loopCheckBlock);
        LlvmValueHandle work = LlvmApi.BuildLoad2(builder, state.I64, workSlot, prefix + "_work_value");
        LlvmValueHandle done = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, work, zero, prefix + "_done");
        LlvmApi.BuildCondBr(builder, done, maybeSignBlock, loopBodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBodyBlock);
        LlvmValueHandle digit = LlvmApi.BuildURem(builder, work, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_digit");
        LlvmApi.BuildStore(builder, LlvmApi.BuildUDiv(builder, work, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_next_work"), workSlot);
        LlvmValueHandle idx = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_idx_value");
        StoreBufferByte(state, buffer, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 31, 0), idx, prefix + "_write_idx"), LlvmApi.BuildAdd(builder, digit, LlvmApi.ConstInt(state.I64, (byte)'0', 0), prefix + "_ascii"));
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, idx, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_idx_next"), indexSlot);
        LlvmApi.BuildBr(builder, loopCheckBlock);
    }

    /// <summary>Sign section of <see cref="EmitSignedIntToString"/>: prepends '-' when the value was negative.</summary>
    private static void EmitSignedIntToStringSign(LlvmCodegenState state, LlvmValueHandle buffer, LlvmValueHandle indexSlot, LlvmValueHandle negativeSlot, LlvmBasicBlockHandle maybeSignBlock, LlvmBasicBlockHandle signBlock, LlvmBasicBlockHandle finishBlock, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);

        LlvmApi.PositionBuilderAtEnd(builder, maybeSignBlock);
        LlvmValueHandle negative = LlvmApi.BuildLoad2(builder, state.I64, negativeSlot, prefix + "_negative_value");
        LlvmValueHandle hasSign = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, negative, zero, prefix + "_has_sign");
        LlvmApi.BuildCondBr(builder, hasSign, signBlock, finishBlock);

        LlvmApi.PositionBuilderAtEnd(builder, signBlock);
        LlvmValueHandle idxBeforeSign = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_idx_before_sign");
        StoreBufferByte(state, buffer, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 31, 0), idxBeforeSign, prefix + "_sign_index"), (byte)'-');
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, idxBeforeSign, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_idx_with_sign"), indexSlot);
        LlvmApi.BuildBr(builder, finishBlock);
    }

    private static LlvmValueHandle EmitIntToHexString(
        LlvmCodegenState state,
        LlvmValueHandle value,
        string prefix,
        bool runtimeManaged = false)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle bufferType = LlvmApi.ArrayType2(state.I8, 32);
        LlvmValueHandle buffer = EmitEntryScratchSlot(state, bufferType, prefix + "_buffer");
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_index");
        LlvmValueHandle workSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_work");
        LlvmValueHandle negativeSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_negative");
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle isNegative = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Slt, value, zero, prefix + "_is_negative");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildZExt(builder, isNegative, state.I64, prefix + "_negative_i64"), negativeSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildSelect(builder, isNegative, LlvmApi.BuildSub(builder, zero, value, prefix + "_magnitude_neg"), value, prefix + "_magnitude"), workSlot);

        var zeroBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_zero");
        var loopCheckBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_loop_check");
        var loopBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_loop_body");
        var prefixBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_prefix");
        var maybeSignBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_maybe_sign");
        var signBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_sign");
        var finishBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_finish");

        LlvmValueHandle isZero = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, value, zero, prefix + "_is_zero");
        LlvmApi.BuildCondBr(builder, isZero, zeroBlock, loopCheckBlock);

        LlvmApi.PositionBuilderAtEnd(builder, zeroBlock);
        StoreBufferByte(state, buffer, LlvmApi.ConstInt(state.I64, 31, 0), (byte)'0');
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 1, 0), indexSlot);
        LlvmApi.BuildBr(builder, prefixBlock);

        EmitIntToHexStringDigits(state, buffer, workSlot, indexSlot, loopCheckBlock, loopBodyBlock, prefixBlock, prefix);
        EmitIntToHexStringPrefixAndSign(state, buffer, indexSlot, negativeSlot, prefixBlock, maybeSignBlock, signBlock, finishBlock, prefix);

        LlvmApi.PositionBuilderAtEnd(builder, finishBlock);
        LlvmValueHandle count = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_count");
        LlvmValueHandle startIndex = LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 32, 0), count, prefix + "_start_index");
        LlvmValueHandle startPtr = GetArrayElementPointer(state, bufferType, buffer, startIndex, prefix + "_start_ptr");
        return EmitHeapStringSliceFromBytesPointer(state, startPtr, count, prefix + "_string", runtimeManaged);
    }

    /// <summary>Digit loop of <see cref="EmitIntToHexString"/>: writes the magnitude's hex digits back-to-front.</summary>
    private static void EmitIntToHexStringDigits(LlvmCodegenState state, LlvmValueHandle buffer, LlvmValueHandle workSlot, LlvmValueHandle indexSlot, LlvmBasicBlockHandle loopCheckBlock, LlvmBasicBlockHandle loopBodyBlock, LlvmBasicBlockHandle prefixBlock, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);

        LlvmApi.PositionBuilderAtEnd(builder, loopCheckBlock);
        LlvmValueHandle work = LlvmApi.BuildLoad2(builder, state.I64, workSlot, prefix + "_work_value");
        LlvmValueHandle done = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, work, zero, prefix + "_done");
        LlvmApi.BuildCondBr(builder, done, prefixBlock, loopBodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBodyBlock);
        LlvmValueHandle nibble = LlvmApi.BuildAnd(builder, work, LlvmApi.ConstInt(state.I64, 0xFUL, 0), prefix + "_nibble");
        LlvmValueHandle isDecimal = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, nibble, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_is_decimal");
        LlvmValueHandle digitAscii = LlvmApi.BuildSelect(
            builder,
            isDecimal,
            LlvmApi.BuildAdd(builder, nibble, LlvmApi.ConstInt(state.I64, (byte)'0', 0), prefix + "_decimal_ascii"),
            LlvmApi.BuildAdd(builder, LlvmApi.BuildSub(builder, nibble, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_hex_alpha_index"), LlvmApi.ConstInt(state.I64, (byte)'a', 0), prefix + "_hex_ascii"),
            prefix + "_ascii");
        LlvmValueHandle idx = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_idx_value");
        StoreBufferByte(state, buffer, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 31, 0), idx, prefix + "_write_idx"), digitAscii);
        LlvmApi.BuildStore(builder, LlvmApi.BuildLShr(builder, work, LlvmApi.ConstInt(state.I64, 4, 0), prefix + "_next_work"), workSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, idx, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_idx_next"), indexSlot);
        LlvmApi.BuildBr(builder, loopCheckBlock);
    }

    /// <summary>Prefix and sign sections of <see cref="EmitIntToHexString"/>: prepends "0x" (reversed) and '-' when negative.</summary>
    private static void EmitIntToHexStringPrefixAndSign(LlvmCodegenState state, LlvmValueHandle buffer, LlvmValueHandle indexSlot, LlvmValueHandle negativeSlot, LlvmBasicBlockHandle prefixBlock, LlvmBasicBlockHandle maybeSignBlock, LlvmBasicBlockHandle signBlock, LlvmBasicBlockHandle finishBlock, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);

        LlvmApi.PositionBuilderAtEnd(builder, prefixBlock);
        LlvmValueHandle idxBeforePrefix = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_idx_before_prefix");
        StoreBufferByte(state, buffer, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 31, 0), idxBeforePrefix, prefix + "_x_index"), (byte)'x');
        LlvmValueHandle idxWithX = LlvmApi.BuildAdd(builder, idxBeforePrefix, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_idx_with_x");
        StoreBufferByte(state, buffer, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 31, 0), idxWithX, prefix + "_zero_index"), (byte)'0');
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, idxWithX, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_idx_with_prefix"), indexSlot);
        LlvmApi.BuildBr(builder, maybeSignBlock);

        LlvmApi.PositionBuilderAtEnd(builder, maybeSignBlock);
        LlvmValueHandle negative = LlvmApi.BuildLoad2(builder, state.I64, negativeSlot, prefix + "_negative_value");
        LlvmValueHandle hasSign = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, negative, zero, prefix + "_has_sign");
        LlvmApi.BuildCondBr(builder, hasSign, signBlock, finishBlock);

        LlvmApi.PositionBuilderAtEnd(builder, signBlock);
        LlvmValueHandle idxBeforeSign = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_idx_before_sign");
        StoreBufferByte(state, buffer, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 31, 0), idxBeforeSign, prefix + "_sign_index"), (byte)'-');
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, idxBeforeSign, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_idx_with_sign"), indexSlot);
        LlvmApi.BuildBr(builder, finishBlock);
    }

    private static LlvmValueHandle EmitFloatToString(
        LlvmCodegenState state,
        LlvmValueHandle value,
        string prefix,
        bool runtimeManaged = false)
        => EmitFloatToDecimalString(state, value, LlvmApi.ConstInt(state.I64, 6, 0),
            trimTrailingZeros: true, prefix, runtimeManaged);

    private static LlvmValueHandle EmitFloatToFixedString(
        LlvmCodegenState state,
        LlvmValueHandle value,
        LlvmValueHandle decimals,
        string prefix,
        bool runtimeManaged = false)
    {
        // Fixed-precision formatting keeps trailing zeros. decimals is clamped to [0, 18] so the
        // 10^decimals fraction scale stays representable in signed i64.
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle maxDecimals = LlvmApi.ConstInt(state.I64, 18, 0);
        LlvmValueHandle belowZero = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Slt, decimals, zero, prefix + "_below_zero");
        LlvmValueHandle clampedLow = LlvmApi.BuildSelect(builder, belowZero, zero, decimals, prefix + "_clamped_low");
        LlvmValueHandle aboveMax = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sgt, clampedLow, maxDecimals, prefix + "_above_max");
        LlvmValueHandle clamped = LlvmApi.BuildSelect(builder, aboveMax, maxDecimals, clampedLow, prefix + "_clamped");
        return EmitFloatToDecimalString(state, value, clamped, trimTrailingZeros: false, prefix, runtimeManaged);
    }

    private static LlvmValueHandle EmitFloatToDecimalString(
        LlvmCodegenState state,
        LlvmValueHandle value,
        LlvmValueHandle decimals,
        bool trimTrailingZeros,
        string prefix,
        bool runtimeManaged)
    {
        // Caller must ensure 0 <= decimals <= 18.
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zeroFloat = LlvmApi.ConstReal(state.F64, 0.0);
        LlvmValueHandle isNegative = LlvmApi.BuildFCmp(builder, LlvmRealPredicate.Olt, value, zeroFloat, prefix + "_is_negative");
        LlvmValueHandle absValue = LlvmApi.BuildSelect(builder, isNegative, LlvmApi.BuildFSub(builder, zeroFloat, value, prefix + "_abs_neg"), value, prefix + "_abs");
        // 2^63 is not representable in signed i64; using the next representable f64 below 2^63
        // keeps FPToSI-to-i64 conversions in defined range for all values on the fixed-format path.
        LlvmValueHandle safeIntegerLimit = LlvmApi.ConstReal(state.F64, 9223372036854773760.0);
        LlvmValueHandle needsScientific = LlvmApi.BuildFCmp(builder, LlvmRealPredicate.Ogt, absValue, safeIntegerLimit, prefix + "_needs_scientific");
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_result");
        LlvmValueHandle normalizedSlot = EmitEntryScratchSlot(state, state.F64, prefix + "_normalized");
        LlvmValueHandle exponentSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_exponent");
        LlvmValueHandle signText = LlvmApi.BuildSelect(builder, isNegative, EmitHeapStringLiteral(state, "-"), EmitHeapStringLiteral(state, ""), prefix + "_sign_text");

        var fixedBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_fixed");
        var scientificInitBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_scientific_init");
        var scientificLoopCheckBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_scientific_loop_check");
        var scientificLoopBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_scientific_loop_body");
        var scientificFinishBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_scientific_finish");
        var mergeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_merge");

        LlvmApi.BuildCondBr(builder, needsScientific, scientificInitBlock, fixedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, fixedBlock);
        LlvmValueHandle fixedUnsigned = EmitUnsignedFloatToDecimalString(state, absValue, decimals, trimTrailingZeros, prefix + "_fixed_unsigned");
        LlvmApi.BuildStore(builder, EmitStringConcat(state, signText, fixedUnsigned, runtimeManaged), resultSlot);
        LlvmApi.BuildBr(builder, mergeBlock);

        EmitFloatToDecimalStringScientific(state, absValue, decimals, trimTrailingZeros, signText, resultSlot, normalizedSlot, exponentSlot,
            scientificInitBlock, scientificLoopCheckBlock, scientificLoopBodyBlock, scientificFinishBlock, mergeBlock, prefix,
            runtimeManaged);

        LlvmApi.PositionBuilderAtEnd(builder, mergeBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, prefix + "_result_value");
    }

    /// <summary>
    /// Scientific path of <see cref="EmitFloatToDecimalString"/>: normalizes the magnitude into
    /// [0, 10) by repeated division, renders mantissa and exponent, and stores "m e+x" (with sign)
    /// into the result slot.
    /// </summary>
    private static void EmitFloatToDecimalStringScientific(
        LlvmCodegenState state,
        LlvmValueHandle absValue,
        LlvmValueHandle decimals,
        bool trimTrailingZeros,
        LlvmValueHandle signText,
        LlvmValueHandle resultSlot,
        LlvmValueHandle normalizedSlot,
        LlvmValueHandle exponentSlot,
        LlvmBasicBlockHandle scientificInitBlock,
        LlvmBasicBlockHandle scientificLoopCheckBlock,
        LlvmBasicBlockHandle scientificLoopBodyBlock,
        LlvmBasicBlockHandle scientificFinishBlock,
        LlvmBasicBlockHandle mergeBlock,
        string prefix,
        bool runtimeManaged)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmApi.PositionBuilderAtEnd(builder, scientificInitBlock);
        LlvmApi.BuildStore(builder, absValue, normalizedSlot);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), exponentSlot);
        LlvmApi.BuildBr(builder, scientificLoopCheckBlock);

        LlvmApi.PositionBuilderAtEnd(builder, scientificLoopCheckBlock);
        LlvmValueHandle normalizedValue = LlvmApi.BuildLoad2(builder, state.F64, normalizedSlot, prefix + "_normalized_value");
        LlvmValueHandle shouldScale = LlvmApi.BuildFCmp(builder, LlvmRealPredicate.Oge, normalizedValue, LlvmApi.ConstReal(state.F64, 10.0), prefix + "_should_scale");
        LlvmApi.BuildCondBr(builder, shouldScale, scientificLoopBodyBlock, scientificFinishBlock);

        LlvmApi.PositionBuilderAtEnd(builder, scientificLoopBodyBlock);
        LlvmApi.BuildStore(builder, LlvmApi.BuildFDiv(builder, normalizedValue, LlvmApi.ConstReal(state.F64, 10.0), prefix + "_normalized_next"), normalizedSlot);
        LlvmValueHandle exponent = LlvmApi.BuildLoad2(builder, state.I64, exponentSlot, prefix + "_exponent_value");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, exponent, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_exponent_next"), exponentSlot);
        LlvmApi.BuildBr(builder, scientificLoopCheckBlock);

        LlvmApi.PositionBuilderAtEnd(builder, scientificFinishBlock);
        LlvmValueHandle normalizedFinal = LlvmApi.BuildLoad2(builder, state.F64, normalizedSlot, prefix + "_normalized_final");
        LlvmValueHandle exponentFinal = LlvmApi.BuildLoad2(builder, state.I64, exponentSlot, prefix + "_exponent_final");
        LlvmValueHandle mantissaText = EmitUnsignedFloatToDecimalString(state, normalizedFinal, decimals, trimTrailingZeros, prefix + "_scientific_mantissa");
        LlvmValueHandle exponentText = EmitNonNegativeIntToString(state, exponentFinal, prefix + "_scientific_exponent");
        LlvmValueHandle scientificResult = EmitStringConcat(state, mantissaText, EmitHeapStringLiteral(state, "e+"));
        scientificResult = EmitStringConcat(state, scientificResult, exponentText);
        LlvmApi.BuildStore(builder, EmitStringConcat(state, signText, scientificResult, runtimeManaged), resultSlot);
        LlvmApi.BuildBr(builder, mergeBlock);
    }

    private static LlvmValueHandle EmitUnsignedFloatToDecimalString(LlvmCodegenState state, LlvmValueHandle absValue, LlvmValueHandle decimals, bool trimTrailingZeros, string prefix)
    {
        // Caller must ensure absValue <= safeIntegerLimit from EmitFloatToDecimalString and
        // 0 <= decimals <= 18 so that 10^decimals fits in signed i64.
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle integerPart = LlvmApi.BuildFPToSI(builder, absValue, state.I64, prefix + "_integer");
        LlvmValueHandle integerAsFloat = LlvmApi.BuildSIToFP(builder, integerPart, state.F64, prefix + "_integer_f64");
        LlvmValueHandle fractional = LlvmApi.BuildFSub(builder, absValue, integerAsFloat, prefix + "_fractional");

        LlvmValueHandle scaleSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_scale");
        LlvmValueHandle scaleCounterSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_scale_counter");
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_result");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 1, 0), scaleSlot);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), scaleCounterSlot);

        var scaleCheckBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_scale_check");
        var scaleBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_scale_body");
        var scaleDoneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_scale_done");
        var fractionBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_fraction");
        var joinBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_join");

        LlvmApi.BuildBr(builder, scaleCheckBlock);

        EmitUnsignedFloatToDecimalStringScaleLoop(state, decimals, scaleSlot, scaleCounterSlot, scaleCheckBlock, scaleBodyBlock, scaleDoneBlock, prefix);
        EmitUnsignedFloatToDecimalStringRender(state, integerPart, fractional, decimals, trimTrailingZeros, scaleSlot, resultSlot, scaleDoneBlock, fractionBlock, joinBlock, prefix);

        LlvmApi.PositionBuilderAtEnd(builder, joinBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, prefix + "_result_value");
    }

    /// <summary>Scale loop of <see cref="EmitUnsignedFloatToDecimalString"/>: computes 10^decimals into the scale slot.</summary>
    private static void EmitUnsignedFloatToDecimalStringScaleLoop(LlvmCodegenState state, LlvmValueHandle decimals, LlvmValueHandle scaleSlot, LlvmValueHandle scaleCounterSlot, LlvmBasicBlockHandle scaleCheckBlock, LlvmBasicBlockHandle scaleBodyBlock, LlvmBasicBlockHandle scaleDoneBlock, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmApi.PositionBuilderAtEnd(builder, scaleCheckBlock);
        LlvmValueHandle scaleCounter = LlvmApi.BuildLoad2(builder, state.I64, scaleCounterSlot, prefix + "_scale_counter_value");
        LlvmValueHandle scaleContinue = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Slt, scaleCounter, decimals, prefix + "_scale_continue");
        LlvmApi.BuildCondBr(builder, scaleContinue, scaleBodyBlock, scaleDoneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, scaleBodyBlock);
        LlvmValueHandle scaleValue = LlvmApi.BuildLoad2(builder, state.I64, scaleSlot, prefix + "_scale_value");
        LlvmApi.BuildStore(builder, LlvmApi.BuildMul(builder, scaleValue, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_scale_next"), scaleSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, scaleCounter, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_scale_counter_next"), scaleCounterSlot);
        LlvmApi.BuildBr(builder, scaleCheckBlock);
    }

    /// <summary>
    /// Render section of <see cref="EmitUnsignedFloatToDecimalString"/>: rounds the scaled
    /// fraction (carrying into the integer part), renders the integer text, and appends the
    /// fractional digits when decimals is positive.
    /// </summary>
    private static void EmitUnsignedFloatToDecimalStringRender(
        LlvmCodegenState state,
        LlvmValueHandle integerPart,
        LlvmValueHandle fractional,
        LlvmValueHandle decimals,
        bool trimTrailingZeros,
        LlvmValueHandle scaleSlot,
        LlvmValueHandle resultSlot,
        LlvmBasicBlockHandle scaleDoneBlock,
        LlvmBasicBlockHandle fractionBlock,
        LlvmBasicBlockHandle joinBlock,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmApi.PositionBuilderAtEnd(builder, scaleDoneBlock);
        LlvmValueHandle scale = LlvmApi.BuildLoad2(builder, state.I64, scaleSlot, prefix + "_scale_final");
        LlvmValueHandle scaleAsFloat = LlvmApi.BuildSIToFP(builder, scale, state.F64, prefix + "_scale_f64");
        LlvmValueHandle scaledFractionalFloat = LlvmApi.BuildFMul(builder, fractional, scaleAsFloat, prefix + "_scaled_fractional_f64");
        LlvmValueHandle scaledFractionalRounded = LlvmApi.BuildFAdd(builder, scaledFractionalFloat, LlvmApi.ConstReal(state.F64, 0.5), prefix + "_scaled_fractional_rounded");
        LlvmValueHandle scaledFractionalRaw = LlvmApi.BuildFPToSI(builder, scaledFractionalRounded, state.I64, prefix + "_scaled_fractional_raw");
        LlvmValueHandle hasCarry = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sge, scaledFractionalRaw, scale, prefix + "_has_carry");
        LlvmValueHandle scaledFractional = LlvmApi.BuildSelect(builder, hasCarry, LlvmApi.ConstInt(state.I64, 0, 0), scaledFractionalRaw, prefix + "_scaled_fractional");
        LlvmValueHandle integerFinal = LlvmApi.BuildSelect(builder, hasCarry, LlvmApi.BuildAdd(builder, integerPart, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_integer_carry"), integerPart, prefix + "_integer_final");
        LlvmValueHandle integerText = EmitSignedIntToString(state, integerFinal, prefix + "_integer_text");
        LlvmApi.BuildStore(builder, integerText, resultSlot);
        LlvmValueHandle hasFraction = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sgt, decimals, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_has_fraction");
        LlvmApi.BuildCondBr(builder, hasFraction, fractionBlock, joinBlock);

        LlvmApi.PositionBuilderAtEnd(builder, fractionBlock);
        LlvmValueHandle withDot = EmitStringConcat(state, integerText, EmitHeapStringLiteral(state, "."));
        LlvmValueHandle fractionText = EmitFractionalDigitsToString(state, scaledFractional, decimals, trimTrailingZeros, prefix + "_fraction_text");
        LlvmApi.BuildStore(builder, EmitStringConcat(state, withDot, fractionText), resultSlot);
        LlvmApi.BuildBr(builder, joinBlock);
    }

    private static LlvmValueHandle EmitFractionalDigitsToString(LlvmCodegenState state, LlvmValueHandle scaledValue, LlvmValueHandle digits, bool trimTrailingZeros, string prefix)
    {
        // Caller must ensure 1 <= digits <= 18 (the 32-byte buffer holds at most 18 digits).
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle bufferType = LlvmApi.ArrayType2(state.I8, 32);
        LlvmValueHandle buffer = EmitEntryScratchSlot(state, bufferType, prefix + "_buffer");
        LlvmValueHandle workSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_work");
        LlvmValueHandle widthSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_width");
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_index");
        LlvmApi.BuildStore(builder, scaledValue, workSlot);
        LlvmApi.BuildStore(builder, digits, widthSlot);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);

        var emitCheckBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_emit_check");
        var emitBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_emit_body");
        var finishBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_finish");

        EmitFractionalDigitsToStringTrim(state, workSlot, widthSlot, emitCheckBlock, trimTrailingZeros, prefix);

        LlvmApi.PositionBuilderAtEnd(builder, emitCheckBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_emit_index");
        LlvmValueHandle emitWidth = LlvmApi.BuildLoad2(builder, state.I64, widthSlot, prefix + "_emit_width");
        LlvmValueHandle done = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, index, emitWidth, prefix + "_emit_done");
        LlvmApi.BuildCondBr(builder, done, finishBlock, emitBodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, emitBodyBlock);
        LlvmValueHandle emitWork = LlvmApi.BuildLoad2(builder, state.I64, workSlot, prefix + "_emit_work");
        LlvmValueHandle digit = LlvmApi.BuildURem(builder, emitWork, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_digit");
        StoreBufferByte(state, buffer, LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 31, 0), index, prefix + "_write_index"), LlvmApi.BuildAdd(builder, digit, LlvmApi.ConstInt(state.I64, (byte)'0', 0), prefix + "_ascii"));
        LlvmApi.BuildStore(builder, LlvmApi.BuildUDiv(builder, emitWork, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_next_work"), workSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_next_index"), indexSlot);
        LlvmApi.BuildBr(builder, emitCheckBlock);

        LlvmApi.PositionBuilderAtEnd(builder, finishBlock);
        LlvmValueHandle count = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_count");
        LlvmValueHandle startIndex = LlvmApi.BuildSub(builder, LlvmApi.ConstInt(state.I64, 32, 0), count, prefix + "_start_index");
        LlvmValueHandle startPtr = GetArrayElementPointer(state, bufferType, buffer, startIndex, prefix + "_start_ptr");
        return EmitHeapStringSliceFromBytesPointer(state, startPtr, count, prefix + "_string");
    }

    /// <summary>
    /// Trim section of <see cref="EmitFractionalDigitsToString"/>: when trimming, strips trailing
    /// zero digits (keeping at least one) before the emit loop; otherwise falls straight through.
    /// </summary>
    private static void EmitFractionalDigitsToStringTrim(LlvmCodegenState state, LlvmValueHandle workSlot, LlvmValueHandle widthSlot, LlvmBasicBlockHandle emitCheckBlock, bool trimTrailingZeros, string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        if (trimTrailingZeros)
        {
            var trimCheckBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_trim_check");
            var trimBodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_trim_body");
            LlvmApi.BuildBr(builder, trimCheckBlock);

            LlvmApi.PositionBuilderAtEnd(builder, trimCheckBlock);
            LlvmValueHandle work = LlvmApi.BuildLoad2(builder, state.I64, workSlot, prefix + "_trim_work");
            LlvmValueHandle width = LlvmApi.BuildLoad2(builder, state.I64, widthSlot, prefix + "_trim_width");
            LlvmValueHandle canTrim = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt, width, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_can_trim");
            LlvmValueHandle trailingZero = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, LlvmApi.BuildURem(builder, work, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_trim_rem"), LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_trailing_zero");
            LlvmApi.BuildCondBr(builder, LlvmApi.BuildAnd(builder, canTrim, trailingZero, prefix + "_should_trim"), trimBodyBlock, emitCheckBlock);

            LlvmApi.PositionBuilderAtEnd(builder, trimBodyBlock);
            LlvmApi.BuildStore(builder, LlvmApi.BuildUDiv(builder, work, LlvmApi.ConstInt(state.I64, 10, 0), prefix + "_trimmed_work"), workSlot);
            LlvmApi.BuildStore(builder, LlvmApi.BuildSub(builder, width, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_trimmed_width"), widthSlot);
            LlvmApi.BuildBr(builder, trimCheckBlock);
        }
        else
        {
            LlvmApi.BuildBr(builder, emitCheckBlock);
        }
    }

    private static LlvmValueHandle EmitHeapStringSliceFromBytesPointer(
        LlvmCodegenState state,
        LlvmValueHandle bytesPtr,
        LlvmValueHandle len,
        string prefix,
        bool runtimeManaged = false)
    {
        // Copy the backing bytes into a fresh OWNED string. Used where the bytes are a transient
        // buffer (e.g. Ashes.Text.fromInt), so a view would dangle. uncons/substring instead build
        // views (EmitStringView) directly, since their backing is a live string.
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle normalizedLen = NormalizeToI64(state, len);
        LlvmValueHandle valueSize = LlvmApi.BuildAdd(builder, normalizedLen,
            LlvmApi.ConstInt(state.I64, 8, 0), prefix + "_size");
        LlvmValueHandle stringRef = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, valueSize, "rc_" + prefix)
            : EmitArenaValueAllocDynamic(state, valueSize);
        StoreMemory(state, stringRef, 0, normalizedLen, prefix + "_len");
        LlvmValueHandle destBytes = GetStringBytesPointer(state, stringRef, prefix + "_dest");
        EmitCopyBytes(state, destBytes, bytesPtr, normalizedLen, prefix + "_copy");
        return stringRef;
    }

    /// <summary>
    /// Affine-accumulator string append (<see cref="IrInst.ConcatStrTip"/>): semantically a string
    /// concat, but the accumulator grows inside a RESERVATION instead of being copied per append.
    /// The loop keeps two slots — the reservation's start and end. When the left operand IS the
    /// reserved string (pointer identity with the recorded start) and the appended bytes fit below
    /// the recorded end, right's bytes are copied onto its end and only the length header grows —
    /// the arena cursor is untouched, so per-iteration scratch allocated above the reservation
    /// (uncons views, tuples, closure results) is irrelevant. Otherwise the fallback concatenates
    /// into a NEW allocation with doubling headroom (capacity = 2x the result) and records it in
    /// the slots: fallbacks are geometric in the accumulator's growth, so total copy work stays
    /// linear in appended bytes. The identity check makes the mutation safe — only a string this
    /// loop itself reserved can match the recorded start (a caller-passed seed never does), and
    /// lowering only arms the instruction for accumulators the affine analysis proved unaliased.
    /// </summary>
    private static LlvmValueHandle EmitConcatStrTip(
        LlvmCodegenState state,
        LlvmValueHandle leftRef,
        LlvmValueHandle rightRef,
        int resvStartSlot,
        int resvEndSlot,
        bool runtimeManaged)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        var extendBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "csr_extend");
        var fallbackBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "csr_fallback");
        var doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "csr_done");
        LlvmValueHandle resultSlot = EmitEntryScratchSlot(state, state.I64, "csr_result");

        LlvmValueHandle la = LoadStringLength(state, leftRef, "csr_la");
        LlvmValueHandle lb = LoadStringLength(state, rightRef, "csr_lb");
        LlvmValueHandle resvStart = LlvmApi.BuildLoad2(builder, state.I64, state.LocalSlots[resvStartSlot], "csr_rstart");
        LlvmValueHandle resvEnd = LlvmApi.BuildLoad2(builder, state.I64, state.LocalSlots[resvEndSlot], "csr_rend");
        LlvmValueHandle accEnd = LlvmApi.BuildAdd(builder,
            LlvmApi.BuildAdd(builder, leftRef, LlvmApi.ConstInt(state.I64, 8, 0), "csr_l8"), la, "csr_acc_end");

        LlvmValueHandle isOurs = LlvmApi.BuildAnd(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, leftRef, resvStart, "csr_identity"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, resvStart, LlvmApi.ConstInt(state.I64, 0, 0), "csr_nonzero"),
            "csr_ours");
        LlvmValueHandle fits = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule,
            LlvmApi.BuildAdd(builder, accEnd, lb, "csr_new_end"), resvEnd, "csr_fits");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildAnd(builder, isOurs, fits, "csr_extendable"), extendBlock, fallbackBlock);

        LlvmApi.PositionBuilderAtEnd(builder, extendBlock);
        EmitConcatStrTipExtend(state, leftRef, rightRef, la, lb, accEnd, resultSlot, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, fallbackBlock);
        EmitConcatStrTipFallback(
            state,
            leftRef,
            rightRef,
            la,
            lb,
            resvStartSlot,
            resvEndSlot,
            runtimeManaged,
            resultSlot,
            doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "csr_final");
    }

    /// <summary>Extend path of <see cref="EmitConcatStrTip"/>: appends in place onto the reserved accumulator.</summary>
    private static void EmitConcatStrTipExtend(LlvmCodegenState state, LlvmValueHandle leftRef, LlvmValueHandle rightRef, LlvmValueHandle la, LlvmValueHandle lb, LlvmValueHandle accEnd, LlvmValueHandle resultSlot, LlvmBasicBlockHandle doneBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // Destination [accEnd, accEnd+lb) is unused reservation space — disjoint from every
        // live byte (the affine analysis keeps the accumulator out of the right operand, so
        // right cannot be a view into it), hence a plain memcpy.
        LlvmValueHandle rightBytes = GetStringBytesPointer(state, rightRef, "csr_ext_rbytes");
        LlvmValueHandle destPtr = LlvmApi.BuildIntToPtr(builder, accEnd, state.I8Ptr, "csr_ext_dest");
        EmitCopyBytes(state, destPtr, rightBytes, lb, "csr_ext_copy");
        StoreMemory(state, leftRef, 0, LlvmApi.BuildAdd(builder, la, lb, "csr_ext_len"), "csr_ext_hdr");
        LlvmApi.BuildStore(builder, leftRef, resultSlot);
        LlvmApi.BuildBr(builder, doneBlock);
    }

    /// <summary>Fallback path of <see cref="EmitConcatStrTip"/>: concatenates into a fresh doubling-headroom allocation and records the new reservation.</summary>
    private static void EmitConcatStrTipFallback(
        LlvmCodegenState state,
        LlvmValueHandle leftRef,
        LlvmValueHandle rightRef,
        LlvmValueHandle la,
        LlvmValueHandle lb,
        int resvStartSlot,
        int resvEndSlot,
        bool runtimeManaged,
        LlvmValueHandle resultSlot,
        LlvmBasicBlockHandle doneBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        // Concatenate into a fresh allocation with doubling headroom and record the new
        // reservation. Handles the caller seed (never matches the identity check), views, a
        // filled reservation, and post-compaction re-reservation alike.
        LlvmValueHandle total = LlvmApi.BuildAdd(builder, la, lb, "csr_fb_total");
        LlvmValueHandle allocSize = LlvmApi.BuildAdd(builder,
            LlvmApi.BuildMul(builder, total, LlvmApi.ConstInt(state.I64, 2, 0), "csr_fb_2x"),
            LlvmApi.ConstInt(state.I64, 8, 0), "csr_fb_size");
        LlvmValueHandle dest = runtimeManaged
            ? EmitRuntimeRcAllocDynamic(state, allocSize, "rc_csr_fb")
            : EmitArenaValueAllocDynamic(state, allocSize);
        StoreMemory(state, dest, 0, total, "csr_fb_hdr");
        LlvmValueHandle destBytes = LlvmApi.BuildIntToPtr(builder,
            LlvmApi.BuildAdd(builder, dest, LlvmApi.ConstInt(state.I64, 8, 0), "csr_fb_d8"), state.I8Ptr, "csr_fb_dbytes");
        LlvmValueHandle leftBytes = GetStringBytesPointer(state, leftRef, "csr_fb_lbytes");
        EmitCopyBytes(state, destBytes, leftBytes, la, "csr_fb_lcopy");
        LlvmValueHandle destTail = LlvmApi.BuildIntToPtr(builder,
            LlvmApi.BuildAdd(builder,
                LlvmApi.BuildAdd(builder, dest, LlvmApi.ConstInt(state.I64, 8, 0), "csr_fb_d8b"), la, "csr_fb_dtail_i"),
            state.I8Ptr, "csr_fb_dtail");
        LlvmValueHandle rightBytesF = GetStringBytesPointer(state, rightRef, "csr_fb_rbytes");
        EmitCopyBytes(state, destTail, rightBytesF, lb, "csr_fb_rcopy");
        if (runtimeManaged)
        {
            EmitRuntimeRcDrop(state, leftRef);
        }
        // Reservation bounds: EmitAllocDynamic reserved align8(allocSize) bytes at dest.
        LlvmValueHandle reservedEnd = LlvmApi.BuildAdd(builder, dest,
            AlignRuntimeSize(state, allocSize, "csr_fb_rsz"), "csr_fb_rend");
        LlvmApi.BuildStore(builder, dest, state.LocalSlots[resvStartSlot]);
        LlvmApi.BuildStore(builder, reservedEnd, state.LocalSlots[resvEndSlot]);
        LlvmApi.BuildStore(builder, dest, resultSlot);
        LlvmApi.BuildBr(builder, doneBlock);
    }

    /// <summary>
    /// ASCII-only case map: copies the source string and flips bit 0x20 on every ASCII letter of
    /// the source case (a-z for <paramref name="upper"/>, A-Z otherwise). Every byte of a multibyte
    /// UTF-8 sequence is >= 0x80 and never matches the letter range, so non-ASCII text passes
    /// through byte-identical — the transform is UTF-8 safe without decoding.
    /// </summary>
    private static LlvmValueHandle EmitAsciiCaseString(
        LlvmCodegenState state,
        LlvmValueHandle sourceRef,
        bool upper,
        string prefix,
        bool runtimeManaged = false)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle len = LoadStringLength(state, sourceRef, prefix + "_len");
        LlvmValueHandle srcBytes = GetStringBytesPointer(state, sourceRef, prefix + "_src");
        LlvmValueHandle result = EmitHeapStringSliceFromBytesPointer(state, srcBytes, len, prefix, runtimeManaged);
        LlvmValueHandle destBytes = GetStringBytesPointer(state, result, prefix + "_dest");

        LlvmValueHandle idxSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_idx_slot");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), idxSlot);
        var checkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_check");
        var bodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_body");
        var doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_done");
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, checkBlock);
        LlvmValueHandle idx = LlvmApi.BuildLoad2(builder, state.I64, idxSlot, prefix + "_idx");
        LlvmValueHandle more = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, idx, len, prefix + "_more");
        LlvmApi.BuildCondBr(builder, more, bodyBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, bodyBlock);
        LlvmValueHandle bytePtr = LlvmApi.BuildGEP2(builder, state.I8, destBytes, [idx], prefix + "_byte_ptr");
        LlvmValueHandle byteVal = LlvmApi.BuildLoad2(builder, state.I8, bytePtr, prefix + "_byte");
        ulong lowBound = upper ? (byte)'a' : (byte)'A';
        ulong highBound = upper ? (byte)'z' : (byte)'Z';
        LlvmValueHandle geLow = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge, byteVal, LlvmApi.ConstInt(state.I8, lowBound, 0), prefix + "_ge_low");
        LlvmValueHandle leHigh = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, byteVal, LlvmApi.ConstInt(state.I8, highBound, 0), prefix + "_le_high");
        LlvmValueHandle isLetter = LlvmApi.BuildAnd(builder, geLow, leHigh, prefix + "_is_letter");
        LlvmValueHandle flipped = LlvmApi.BuildXor(builder, byteVal, LlvmApi.ConstInt(state.I8, 0x20, 0), prefix + "_flipped");
        LlvmValueHandle mapped = LlvmApi.BuildSelect(builder, isLetter, flipped, byteVal, prefix + "_mapped");
        LlvmApi.BuildStore(builder, mapped, bytePtr);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, idx, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_idx_next"), idxSlot);
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return result;
    }

    private static void EmitConditionalWrite(LlvmCodegenState state, LlvmValueHandle condition, string whenTrue, string whenFalse, bool appendNewline)
    {
        var trueBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "bool_true");
        var falseBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "bool_false");
        var continueBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "bool_continue");
        LlvmApi.BuildCondBr(state.Target.Builder, condition, trueBlock, falseBlock);

        LlvmApi.PositionBuilderAtEnd(state.Target.Builder, trueBlock);
        EmitWriteBytes(
            state,
            EmitStackByteArray(state, System.Text.Encoding.UTF8.GetBytes(whenTrue)),
            LlvmApi.ConstInt(state.I64, (ulong)whenTrue.Length, 0));
        if (appendNewline)
        {
            EmitWriteBytes(state, EmitStackByteArray(state, [10]), LlvmApi.ConstInt(state.I64, 1, 0));
        }
        LlvmApi.BuildBr(state.Target.Builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(state.Target.Builder, falseBlock);
        EmitWriteBytes(state, EmitStackByteArray(state, System.Text.Encoding.UTF8.GetBytes(whenFalse)), LlvmApi.ConstInt(state.I64, (ulong)whenFalse.Length, 0));
        if (appendNewline)
        {
            EmitWriteBytes(state, EmitStackByteArray(state, [10]), LlvmApi.ConstInt(state.I64, 1, 0));
        }
        LlvmApi.BuildBr(state.Target.Builder, continueBlock);

        LlvmApi.PositionBuilderAtEnd(state.Target.Builder, continueBlock);
    }

    // A string object in a stack slot of the current function, with no reference-count header in
    // front of it: fit only for a value that never leaves the function and is never retained or
    // released, a panic message or a comparison operand. A string a program can keep (an error
    // message in a Result) is a heap string literal (EmitHeapStringLiteral), whose header holds the
    // immortal count.
    private static LlvmValueHandle EmitStackStringObject(LlvmCodegenState state, string value)
    {
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(value);
        LlvmTypeHandle objectType = LlvmApi.ArrayType2(state.I8, (uint)(utf8.Length + 8));
        LlvmValueHandle storage = EmitEntryScratchSlot(state, objectType, "str_obj");
        LlvmValueHandle lenPtr = LlvmApi.BuildBitCast(state.Target.Builder, storage, state.I64Ptr, "str_obj_len_ptr");
        LlvmApi.BuildStore(state.Target.Builder, LlvmApi.ConstInt(state.I64, (ulong)utf8.Length, 0), lenPtr);

        if (utf8.Length > 0)
        {
            LlvmValueHandle bytesPtr = GetArrayElementPointer(state, objectType, storage, LlvmApi.ConstInt(state.I64, 8, 0), "str_obj_bytes");
            LlvmValueHandle srcPtr = CreateGlobalConstantBytes(state, utf8, "str_obj_data");
            LlvmApi.BuildMemCpy(state.Target.Builder, bytesPtr, 1, srcPtr, 1,
                LlvmApi.ConstInt(state.I64, (ulong)utf8.Length, 0));
        }

        return LlvmApi.BuildPtrToInt(state.Target.Builder, storage, state.I64, "str_obj_i64");
    }

    private static LlvmValueHandle EmitStackByteArray(LlvmCodegenState state, IReadOnlyList<byte> bytes)
    {
        LlvmTypeHandle arrayType = LlvmApi.ArrayType2(state.I8, (uint)bytes.Count);
        LlvmValueHandle storage = EmitEntryScratchSlot(state, arrayType, "byte_array");

        if (bytes.Count > 0)
        {
            LlvmValueHandle destPtr = GetArrayElementPointer(state, arrayType, storage, LlvmApi.ConstInt(state.I64, 0, 0), "byte_array_dest");
            LlvmValueHandle srcPtr = CreateGlobalConstantBytes(state, bytes, "byte_data");
            LlvmApi.BuildMemCpy(state.Target.Builder, destPtr, 1, srcPtr, 1,
                LlvmApi.ConstInt(state.I64, (ulong)bytes.Count, 0));
        }

        return GetArrayElementPointer(state, arrayType, storage, LlvmApi.ConstInt(state.I64, 0, 0), "byte_array_ptr");
    }

    private static void StoreBufferByte(LlvmCodegenState state, LlvmValueHandle buffer, LlvmValueHandle index, byte value)
    {
        StoreBufferByte(state, buffer, index, LlvmApi.ConstInt(state.I64, value, 0));
    }

    private static void StoreBufferByte(LlvmCodegenState state, LlvmValueHandle buffer, LlvmValueHandle index, LlvmValueHandle value)
    {
        LlvmValueHandle ptr = GetArrayElementPointer(state, LlvmApi.ArrayType2(state.I8, 32), buffer, index, "buf_ptr");
        LlvmValueHandle byteValue = LlvmApi.GetTypeKind(LlvmApi.TypeOf(value)) == LlvmTypeKind.Integer && LlvmApi.GetIntTypeWidth(LlvmApi.TypeOf(value)) == 8
            ? value
            : LlvmApi.BuildTrunc(state.Target.Builder, value, state.I8, "to_i8");
        LlvmApi.BuildStore(state.Target.Builder, byteValue, ptr);
    }

    private static LlvmValueHandle GetArrayElementPointer(LlvmCodegenState state, LlvmTypeHandle arrayType, LlvmValueHandle storage, LlvmValueHandle index, string name)
    {
        return LlvmApi.BuildGEP2(state.Target.Builder,
            arrayType,
            storage,
            [
                LlvmApi.ConstInt(state.I64, 0, 0),
                index
            ],
            name);
    }
}
