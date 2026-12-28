using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

/// <summary>
/// Region quarantine (compiling with ASHES_ARENA_POISON=2): released arena memory is never handed out
/// again. The poison of ASHES_ARENA_POISON=1 lasts until the next allocation, and a loop allocates the
/// same shapes at the same addresses each time round, so a stale read of the last round finds a valid
/// value of this one.
/// <para>
/// A restore leaves the cursor where it is, so the copy-outs behind it take fresh addresses and still
/// read the abandoned range. The reclaim that follows releases everything between the saved cursor
/// and the abandoned one, the results of earlier copy-outs of the same scope included: that is what
/// the restored cursor would have written over. Whole pages in it are made inaccessible, which gives
/// their memory back, and the rest is filled with a poison word. A chunk that ends up released whole,
/// and the chunks of a finished worker or task, become inaccessible instead of being returned to the
/// operating system, which could map them again at the same address.
/// </para>
/// <para>
/// Every load of a cell's word, a tag, a captured variable or a string's length compares what it read
/// with the poison and ends the program with <c>released region read</c>. Only the upper half of the
/// word is compared, which the marker words below share, so the first words of a released range are
/// caught as well.
/// </para>
/// <para>
/// A released range starts with a marker and its length. A later release of a range around it steps
/// over it, so each byte is filled once however often a loop releases the same scope.
/// </para>
/// </summary>
internal static partial class LlvmCodegen
{
    private const string RegionQuarantineHelperName = "__ashes_region_quarantine";
    private const string RegionReleaseHelperName = "__ashes_region_release";
    private const string RegionSealHelperName = "__ashes_region_seal";
    private const string ReleasedRegionReadHelperName = "__ashes_released_region_read";
    private const string RegionSealCountName = "__ashes_region_seals";

    private const ulong RegionPoisonWord = 0xA5A5_A5A5_A5A5_A5A5;
    private const ulong RegionPoisonUpperHalf = 0xA5A5_A5A5;
    private const ulong RegionRunMarker = 0xA5A5_A5A5_3C5A_C35A;
    private const int RegionRunHeaderBytes = 16;

    // Each inaccessible stretch between live pages splits a mapping in two, and Linux allows a
    // process about 65,000 of them. Past this many separate stretches pages are only filled.
    private const ulong RegionSealLimit = 24_000;

    private static bool RegionQuarantineEnabled
        => string.Equals(Environment.GetEnvironmentVariable("ASHES_ARENA_POISON"), "2", StringComparison.Ordinal);

    // The largest page size a supported kernel of the target uses.
    private static ulong RegionPageBytes(LlvmCodegenState state) => IsArm64Flavor(state.Flavor) ? 1UL << 16 : 1UL << 12;

    private static LlvmValueHandle RegionWord(LlvmCodegenState state, ulong value) => LlvmApi.ConstInt(state.I64, value, 0);

    /// <summary>The value loaded, once it is known not to be the poison of released memory.</summary>
    private static LlvmValueHandle EmitCheckedRegionLoad(LlvmCodegenState state, LlvmValueHandle value, string name)
    {
        if (!RegionQuarantineEnabled)
        {
            return value;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle staleBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, name + "_released");
        LlvmBasicBlockHandle validBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, name + "_valid");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
                LlvmApi.BuildLShr(builder, value, RegionWord(state, 32), name + "_upper"),
                RegionWord(state, RegionPoisonUpperHalf), name + "_is_poison"),
            staleBlock, validBlock);

        LlvmApi.PositionBuilderAtEnd(builder, staleBlock);
        LlvmTypeHandle helperType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), []);
        LlvmApi.BuildCall2(builder, helperType,
            GetOrEmitRegionHelper(state, ReleasedRegionReadHelperName, helperType, (helper, _) =>
            {
                EmitLeakCheckReport(helper);
                EmitPoisonedBuildAbort(helper, "released region read\n");
            }), [], "");
        LlvmApi.BuildUnreachable(builder);

        LlvmApi.PositionBuilderAtEnd(builder, validBlock);
        return value;
    }

    // An internal function emitted once per module, in a state of its own with this thread's arenas.
    private static LlvmValueHandle GetOrEmitRegionHelper(
        LlvmCodegenState state,
        string name,
        LlvmTypeHandle helperType,
        Action<LlvmCodegenState, LlvmValueHandle> emitBody)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, name);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmMetadataHandle savedLocation = LlvmApi.GetCurrentDebugLocation2(builder);
        LlvmApi.SetCurrentDebugLocation2(builder, default);
        LlvmValueHandle fn = LlvmApi.AddFunction(state.Target.Module, name, helperType);
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.PositionBuilderAtEnd(builder, LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry"));
        emitBody(state with
        {
            Function = fn,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            IsEntry = false,
        }, fn);
        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        LlvmApi.SetCurrentDebugLocation2(builder, savedLocation);
        return fn;
    }

    private static LlvmBasicBlockHandle RegionBlock(LlvmCodegenState state, string name)
        => LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "region_" + name);

    /// <summary>Records the cursor a restore would have gone back to and the one it keeps.</summary>
    private static void EmitRegionQuarantineRecord(LlvmCodegenState state, int preRestoreEndSlot, LlvmValueHandle savedCursor)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmApi.BuildStore(builder, savedCursor, ArenaPoisonCursorSlot(state, ~preRestoreEndSlot));
        LlvmApi.BuildStore(builder,
            LlvmApi.BuildLoad2(builder, state.I64, state.HeapCursorSlot, "region_abandoned_cursor"),
            ArenaPoisonCursorSlot(state, preRestoreEndSlot));
    }

    /// <summary>Releases what the matching restore abandoned; nothing when no restore ran.</summary>
    private static void EmitRegionQuarantineRelease(LlvmCodegenState state, int preRestoreEndSlot, LlvmValueHandle savedEnd, LlvmValueHandle preRestoreEnd)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle savedSlot = ArenaPoisonCursorSlot(state, ~preRestoreEndSlot);
        LlvmValueHandle savedCursor = LlvmApi.BuildLoad2(builder, state.I64, savedSlot, "region_saved_cursor");
        LlvmApi.BuildStore(builder, RegionWord(state, 0), savedSlot);
        LlvmValueHandle abandoned = LlvmApi.BuildLoad2(builder, state.I64, ArenaPoisonCursorSlot(state, preRestoreEndSlot), "region_abandoned");
        LlvmTypeHandle helperType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64, state.I64, state.I64, state.I64]);
        LlvmApi.BuildCall2(builder, helperType,
            GetOrEmitRegionHelper(state, RegionQuarantineHelperName, helperType, EmitRegionQuarantineBody),
            [savedCursor, savedEnd, abandoned, preRestoreEnd], "");
    }

    // quarantine(savedCursor, savedEnd, abandonedCursor, abandonedEnd). The chunks between the two are
    // sealed whole and leave the chunk list, so a loop that releases the same scope walks them once.
    private static void EmitRegionQuarantineBody(LlvmCodegenState state, LlvmValueHandle fn)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle savedCursor = LlvmApi.GetParam(fn, 0);
        LlvmValueHandle savedEnd = LlvmApi.GetParam(fn, 1);
        LlvmValueHandle abandonedCursor = LlvmApi.GetParam(fn, 2);
        LlvmValueHandle abandonedEnd = LlvmApi.GetParam(fn, 3);
        LlvmBasicBlockHandle ranBlock = RegionBlock(state, "restored");
        LlvmBasicBlockHandle sameBlock = RegionBlock(state, "same_chunk");
        LlvmBasicBlockHandle laterBlock = RegionBlock(state, "later_chunk");
        LlvmBasicBlockHandle walkBlock = RegionBlock(state, "walk");
        LlvmBasicBlockHandle sealBlock = RegionBlock(state, "seal_chunk");
        LlvmBasicBlockHandle linkBlock = RegionBlock(state, "link");
        LlvmBasicBlockHandle doneBlock = RegionBlock(state, "done");
        LlvmValueHandle endSlot = EmitEntryScratchSlot(state, state.I64, "region_walk_end");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, savedCursor, RegionWord(state, 0), "region_no_restore"), doneBlock, ranBlock);

        LlvmApi.PositionBuilderAtEnd(builder, ranBlock);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, savedEnd, abandonedEnd, "region_one_chunk"), sameBlock, laterBlock);

        LlvmApi.PositionBuilderAtEnd(builder, sameBlock);
        EmitRegionReleaseCall(state, savedCursor, abandonedCursor);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, laterBlock);
        LlvmValueHandle lastBase = LoadMemory(state, abandonedEnd, 0, "region_last_base");
        EmitRegionReleaseCall(state, LlvmApi.BuildAdd(builder, lastBase, RegionWord(state, ChunkHeaderBytes), "region_last_first"), abandonedCursor);
        LlvmApi.BuildStore(builder, LoadMemory(state, lastBase, 0, "region_last_previous"), endSlot);
        LlvmApi.BuildBr(builder, walkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, walkBlock);
        LlvmValueHandle end = LlvmApi.BuildLoad2(builder, state.I64, endSlot, "region_walked_end");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, end, savedEnd, "region_walked_all"), linkBlock, sealBlock);

        LlvmApi.PositionBuilderAtEnd(builder, sealBlock);
        LlvmValueHandle chunkBase = LoadMemory(state, end, 0, "region_chunk_base");
        LlvmApi.BuildStore(builder, LoadMemory(state, chunkBase, 0, "region_chunk_previous"), endSlot);
        EmitMakeInaccessible(state, chunkBase, LlvmApi.BuildSub(builder,
            LlvmApi.BuildAdd(builder, end, RegionWord(state, ChunkFooterBytes), "region_chunk_top"), chunkBase, "region_chunk_size"), "region_chunk");
        LlvmApi.BuildBr(builder, walkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, linkBlock);
        StoreMemory(state, lastBase, 0, savedEnd, "region_relink");
        EmitRegionReleaseCall(state, savedCursor, savedEnd);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);
    }

    private static void EmitRegionReleaseCall(LlvmCodegenState state, LlvmValueHandle from, LlvmValueHandle to)
    {
        LlvmTypeHandle helperType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64, state.I64]);
        LlvmApi.BuildCall2(state.Target.Builder, helperType,
            GetOrEmitRegionHelper(state, RegionReleaseHelperName, helperType, EmitRegionReleaseBody), [from, to], "");
    }

    private static LlvmValueHandle EmitRegionAlign(LlvmCodegenState state, LlvmValueHandle address, ulong unit, bool up, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle moved = up ? LlvmApi.BuildAdd(builder, address, RegionWord(state, unit - 1), name + "_up") : address;
        return LlvmApi.BuildAnd(builder, moved, RegionWord(state, ~(unit - 1)), name);
    }

    // release(from, to), both in one chunk. Fills the words, steps over the ranges released before,
    // and seals the whole pages between the header and `to` that are not sealed yet. The page of a
    // range's header stays accessible until a release around it seals it with the rest.
    private static void EmitRegionReleaseBody(LlvmCodegenState state, LlvmValueHandle fn)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle first = EmitRegionAlign(state, LlvmApi.GetParam(fn, 0), 8, up: true, "region_first");
        LlvmValueHandle top = EmitRegionAlign(state, LlvmApi.GetParam(fn, 1), 8, up: false, "region_top");
        LlvmBasicBlockHandle startBlock = RegionBlock(state, "start");
        LlvmBasicBlockHandle nextBlock = RegionBlock(state, "next_word");
        LlvmBasicBlockHandle wordBlock = RegionBlock(state, "word");
        LlvmBasicBlockHandle fillBlock = RegionBlock(state, "fill");
        LlvmBasicBlockHandle runBlock = RegionBlock(state, "run");
        LlvmBasicBlockHandle finishBlock = RegionBlock(state, "finish");
        LlvmBasicBlockHandle doneBlock = RegionBlock(state, "released");
        LlvmValueHandle cursorSlot = EmitEntryScratchSlot(state, state.I64, "region_cursor");
        LlvmValueHandle pendingSlot = EmitEntryScratchSlot(state, state.I64, "region_pending");
        LlvmValueHandle adjacentSlot = EmitEntryScratchSlot(state, state.I64, "region_adjacent");
        LlvmValueHandle header = RegionWord(state, RegionRunHeaderBytes);
        LlvmValueHandle fits = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule,
            LlvmApi.BuildAdd(builder, first, header, "region_header_end"), top, "region_holds_header");
        LlvmApi.BuildCondBr(builder, fits, startBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, startBlock);
        LlvmApi.BuildStore(builder, first, cursorSlot);
        LlvmApi.BuildStore(builder, RegionWord(state, 0), adjacentSlot);
        LlvmApi.BuildStore(builder, EmitRegionAlign(state,
            LlvmApi.BuildAdd(builder, first, header, "region_behind_header"), RegionPageBytes(state), up: true, "region_first_page"), pendingSlot);
        LlvmApi.BuildBr(builder, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        LlvmValueHandle at = LlvmApi.BuildLoad2(builder, state.I64, cursorSlot, "region_at");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, at, top, "region_more"), wordBlock, finishBlock);

        LlvmApi.PositionBuilderAtEnd(builder, wordBlock);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            LoadMemory(state, at, 0, "region_word"), RegionWord(state, RegionRunMarker), "region_is_run"), runBlock, fillBlock);

        LlvmApi.PositionBuilderAtEnd(builder, fillBlock);
        StoreMemory(state, at, 0, RegionWord(state, RegionPoisonWord), "region_fill");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, at, RegionWord(state, 8), "region_after_word"), cursorSlot);
        LlvmApi.BuildBr(builder, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, runBlock);
        EmitRegionStepOverRun(state, at, cursorSlot, pendingSlot, adjacentSlot, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, finishBlock);
        EmitRegionSealCall(state, LlvmApi.BuildLoad2(builder, state.I64, pendingSlot, "region_last_pending"),
            EmitRegionAlign(state, top, RegionPageBytes(state), up: false, "region_last_page"),
            LlvmApi.BuildLoad2(builder, state.I64, adjacentSlot, "region_last_adjacent"));
        StoreMemory(state, first, 0, RegionWord(state, RegionRunMarker), "region_marker");
        StoreMemory(state, first, 8, LlvmApi.BuildOr(builder, RegionWord(state, RegionPoisonUpperHalf << 32),
            LlvmApi.BuildLShr(builder, LlvmApi.BuildSub(builder, top, first, "region_bytes"), RegionWord(state, 3), "region_words"), "region_length"), "region_length");
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);
    }

    // The range released before starts at `at`: its header becomes poison, the pages up to its sealed
    // ones are sealed with them, and the walk goes on behind it.
    private static void EmitRegionStepOverRun(
        LlvmCodegenState state,
        LlvmValueHandle at,
        LlvmValueHandle cursorSlot,
        LlvmValueHandle pendingSlot,
        LlvmValueHandle adjacentSlot,
        LlvmBasicBlockHandle nextBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle sealedBlock = RegionBlock(state, "run_sealed");
        LlvmValueHandle words = LlvmApi.BuildAnd(builder, LoadMemory(state, at, 8, "region_run_length"), RegionWord(state, uint.MaxValue), "region_run_words");
        LlvmValueHandle behind = LlvmApi.BuildAdd(builder, at, LlvmApi.BuildShl(builder, words, RegionWord(state, 3), "region_run_bytes"), "region_run_end");
        StoreMemory(state, at, 0, RegionWord(state, RegionPoisonWord), "region_run_fill");
        StoreMemory(state, at, 8, RegionWord(state, RegionPoisonWord), "region_run_fill_length");
        LlvmApi.BuildStore(builder, behind, cursorSlot);
        LlvmValueHandle sealedFrom = EmitRegionAlign(state,
            LlvmApi.BuildAdd(builder, at, RegionWord(state, RegionRunHeaderBytes), "region_run_behind_header"), RegionPageBytes(state), up: true, "region_run_first_page");
        LlvmValueHandle sealedTo = EmitRegionAlign(state, behind, RegionPageBytes(state), up: false, "region_run_last_page");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, sealedFrom, sealedTo, "region_run_has_pages"), sealedBlock, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, sealedBlock);
        EmitRegionSealCall(state, LlvmApi.BuildLoad2(builder, state.I64, pendingSlot, "region_run_pending"), sealedFrom, RegionWord(state, 1));
        LlvmApi.BuildStore(builder, sealedTo, pendingSlot);
        LlvmApi.BuildStore(builder, RegionWord(state, 1), adjacentSlot);
        LlvmApi.BuildBr(builder, nextBlock);
    }

    private static void EmitRegionSealCall(LlvmCodegenState state, LlvmValueHandle from, LlvmValueHandle to, LlvmValueHandle adjacent)
    {
        LlvmTypeHandle helperType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64, state.I64, state.I64]);
        LlvmApi.BuildCall2(state.Target.Builder, helperType,
            GetOrEmitRegionHelper(state, RegionSealHelperName, helperType, EmitRegionSealBody), [from, to, adjacent], "");
    }

    // seal(from, to, adjacent), page addresses. A stretch beside a sealed one splits no mapping.
    private static void EmitRegionSealBody(LlvmCodegenState state, LlvmValueHandle fn)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle from = LlvmApi.GetParam(fn, 0);
        LlvmValueHandle to = LlvmApi.GetParam(fn, 1);
        LlvmBasicBlockHandle pagesBlock = RegionBlock(state, "seal_pages");
        LlvmBasicBlockHandle countBlock = RegionBlock(state, "seal_count");
        LlvmBasicBlockHandle sealBlock = RegionBlock(state, "seal");
        LlvmBasicBlockHandle doneBlock = RegionBlock(state, "seal_done");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, from, to, "region_has_pages"), pagesBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, pagesBlock);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, LlvmApi.GetParam(fn, 2), RegionWord(state, 0), "region_separate"), countBlock, sealBlock);

        LlvmApi.PositionBuilderAtEnd(builder, countBlock);
        LlvmValueHandle counter = LlvmApi.GetNamedGlobal(state.Target.Module, RegionSealCountName);
        LlvmValueHandle seals = EmitAtomicFetchAdd(state, LlvmApi.BuildPtrToInt(builder, counter, state.I64, "region_seals_address"), 1, "region_seals");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, seals, RegionWord(state, RegionSealLimit), "region_may_seal"), sealBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, sealBlock);
        EmitMakeInaccessible(state, from, LlvmApi.BuildSub(builder, to, from, "region_seal_size"), "region_seal");
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);
    }

    // Gives the pages' memory back and keeps their addresses taken; an access faults.
    private static void EmitMakeInaccessible(LlvmCodegenState state, LlvmValueHandle address, LlvmValueHandle sizeBytes, string name)
    {
        if (!IsLinuxFlavor(state.Flavor))
        {
            EmitWindowsVirtualFree(state, address, sizeBytes, WindowsMemDecommit, name);
            return;
        }

        EmitLinuxSyscall6(state, SyscallMmap,
            address,
            sizeBytes,
            RegionWord(state, (ulong)MmapProtNone),
            RegionWord(state, (ulong)(MmapPrivateAnonymous | MmapFixed | MmapNoReserve)),
            LlvmApi.ConstInt(state.I64, unchecked((ulong)(-1L)), 1),
            RegionWord(state, 0),
            name + "_inaccessible");
    }

    /// <summary>
    /// Returns a chunk of a finished worker's or task's arena to the operating system. Under
    /// quarantine its addresses stay taken and inaccessible.
    /// </summary>
    private static void EmitFreeArenaChunk(LlvmCodegenState state, LlvmValueHandle chunkBase, LlvmValueHandle sizeBytes, string prefix)
    {
        if (RegionQuarantineEnabled)
        {
            EmitMakeInaccessible(state, chunkBase, sizeBytes, prefix);
            return;
        }

        EmitFreeOsMemory(state, chunkBase, sizeBytes, prefix);
    }

    private static void AddRegionQuarantineGlobal(LlvmTargetContext target, LlvmTypeHandle i64)
    {
        if (RegionQuarantineEnabled)
        {
            AddZeroInitializedI64Global(target, i64, RegionSealCountName);
        }
    }
}
