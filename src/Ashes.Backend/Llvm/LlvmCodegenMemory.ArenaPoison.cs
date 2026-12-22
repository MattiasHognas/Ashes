using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

/// <summary>
/// Arena poisoning (compiling with ASHES_ARENA_POISON=1): every arena release overwrites the
/// bytes it gives back, so a value read after its region was reset shows the poison pattern
/// instead of the bytes that happened to survive. The restore records the cursor it abandons;
/// the reclaim that follows it, after the copy-outs that still read the abandoned range, fills
/// from the cursor those copy-outs left up to the recorded one. Chunks the reclaim returns to
/// the operating system are not filled: a read there already faults. A chunk the arena maps later
/// is filled before its first allocation, since the operating system may hand back the address
/// range of a returned chunk, zeroed, and a stale read there would see an empty value.
/// </summary>
internal static partial class LlvmCodegen
{
    private const string ArenaPoisonHelperName = "__ashes_arena_poison";

    // An invalid pointer (non-canonical on x86-64 and arm64), an implausible length and an
    // unknown constructor tag, and distinct from the 0xDD of a poisoned reference-counted cell.
    private const byte ArenaPoisonByte = 0xA5;

    private static bool ArenaPoisonEnabled
        => string.Equals(Environment.GetEnvironmentVariable("ASHES_ARENA_POISON"), "1", StringComparison.Ordinal);

    private const string ArenaPoisonHeapGrowHelperName = "__ashes_heap_grow_poisoned";

    // Only the scope arena: the to-space and blob arenas are never restored, and the
    // reference-counted region has its own poison.
    private static bool PoisonsFreshArenaChunks(LlvmCodegenState state, LlvmValueHandle cursorSlot)
        => ArenaPoisonEnabled && cursorSlot.Ptr == state.HeapCursorSlot.Ptr;

    /// <summary>Fills the usable range of a chunk the arena just mapped.</summary>
    private static void EmitArenaPoisonFreshChunk(LlvmCodegenState state, LlvmValueHandle chunkBase, LlvmValueHandle chunkSize)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle first = LlvmApi.BuildAdd(builder, chunkBase,
            LlvmApi.ConstInt(state.I64, ChunkHeaderBytes, 0), "arena_poison_fresh_first");
        LlvmApi.BuildMemSet(builder,
            LlvmApi.BuildIntToPtr(builder, first, state.I8Ptr, "arena_poison_fresh_ptr"),
            LlvmApi.ConstInt(state.I8, ArenaPoisonByte, 0),
            LlvmApi.BuildSub(builder, chunkSize, LlvmApi.ConstInt(state.I64, ChunkOverheadBytes, 0), "arena_poison_fresh_size"),
            1);
    }
    private static LlvmTypeHandle ArenaPoisonHelperType(LlvmCodegenState state) =>
        LlvmApi.FunctionType(
            LlvmApi.VoidTypeInContext(state.Target.Context),
            [state.I64, state.I64, state.I64, state.I64, state.I64]);

    // One zero-initialized stack slot per restore/reclaim pair of a function, keyed by the pair's
    // pre-restore-end local. Zero means no restore ran since the last reclaim.
    private static LlvmValueHandle ArenaPoisonCursorSlot(LlvmCodegenState state, int preRestoreEndSlot)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle function = LlvmApi.GetBasicBlockParent(LlvmApi.GetInsertBlock(builder));
        (nint, int) key = (function.Ptr, preRestoreEndSlot);
        if (state.ArenaPoisonCursorSlots.TryGetValue(key, out LlvmValueHandle slot))
        {
            return slot;
        }

        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmMetadataHandle savedLocation = LlvmApi.GetCurrentDebugLocation2(builder);
        LlvmBasicBlockHandle entryBlock = LlvmApi.GetEntryBasicBlock(function);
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
        slot = LlvmApi.BuildAlloca(builder, state.I64, "arena_poison_cursor_slot");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), slot);
        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        LlvmApi.SetCurrentDebugLocation2(builder, savedLocation);
        state.ArenaPoisonCursorSlots[key] = slot;
        return slot;
    }

    /// <summary>Records the cursor a restore is about to abandon.</summary>
    private static void EmitArenaPoisonRecordCursor(LlvmCodegenState state, int preRestoreEndSlot)
    {
        if (!ArenaPoisonEnabled)
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle slot = ArenaPoisonCursorSlot(state, preRestoreEndSlot);
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, state.HeapCursorSlot, "arena_poison_pre_cursor");
        LlvmApi.BuildStore(builder, cursor, slot);
    }

    /// <summary>
    /// Fills the range the matching restore released and nothing has reallocated since:
    /// from the current cursor to the recorded pre-restore cursor when both lie in the saved
    /// chunk, or to the end of the saved chunk when the released range ran on into later chunks.
    /// </summary>
    private static void EmitArenaPoisonReleasedRange(
        LlvmCodegenState state,
        int preRestoreEndSlot,
        LlvmValueHandle savedEnd,
        LlvmValueHandle preRestoreEnd)
    {
        if (!ArenaPoisonEnabled)
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle slot = ArenaPoisonCursorSlot(state, preRestoreEndSlot);
        LlvmValueHandle preCursor = LlvmApi.BuildLoad2(builder, state.I64, slot, "arena_poison_recorded_cursor");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), slot);
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, state.HeapCursorSlot, "arena_poison_cursor");
        LlvmValueHandle end = LlvmApi.BuildLoad2(builder, state.I64, state.HeapEndSlot, "arena_poison_end");
        LlvmApi.BuildCall2(
            builder,
            ArenaPoisonHelperType(state),
            GetOrEmitArenaPoisonHelper(state),
            [preCursor, preRestoreEnd, savedEnd, cursor, end],
            "");
    }

    // __ashes_arena_poison(preCursor, preEnd, savedEnd, cursor, end)
    private static LlvmValueHandle GetOrEmitArenaPoisonHelper(LlvmCodegenState state)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, ArenaPoisonHelperName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmMetadataHandle savedLocation = LlvmApi.GetCurrentDebugLocation2(builder);
        LlvmApi.SetCurrentDebugLocation2(builder, default);
        LlvmValueHandle fn = LlvmApi.AddFunction(state.Target.Module, ArenaPoisonHelperName, ArenaPoisonHelperType(state));
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("nounwind"), 0));

        LlvmValueHandle preCursor = LlvmApi.GetParam(fn, 0);
        LlvmValueHandle preEnd = LlvmApi.GetParam(fn, 1);
        LlvmValueHandle savedEnd = LlvmApi.GetParam(fn, 2);
        LlvmValueHandle cursor = LlvmApi.GetParam(fn, 3);
        LlvmValueHandle end = LlvmApi.GetParam(fn, 4);
        LlvmBasicBlockHandle entryBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry");
        LlvmBasicBlockHandle fillBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "arena_poison_fill");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "arena_poison_done");

        LlvmApi.PositionBuilderAtEnd(builder, entryBlock);
        // Nothing to fill when no restore ran, or when a copy-out after the restore already moved
        // the arena on to a fresh chunk (the saved chunk's tail then stays as it is).
        LlvmValueHandle recorded = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, preCursor,
            LlvmApi.ConstInt(state.I64, 0, 0), "arena_poison_recorded");
        LlvmValueHandle inSavedChunk = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, end, savedEnd, "arena_poison_in_saved_chunk");
        LlvmValueHandle sameChunk = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, preEnd, savedEnd, "arena_poison_same_chunk");
        LlvmValueHandle top = LlvmApi.BuildSelect(builder, sameChunk, preCursor, savedEnd, "arena_poison_top");
        LlvmValueHandle nonEmpty = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, cursor, top, "arena_poison_non_empty");
        LlvmValueHandle fill = LlvmApi.BuildAnd(builder, LlvmApi.BuildAnd(builder, recorded, inSavedChunk, "arena_poison_known"),
            nonEmpty, "arena_poison_should_fill");
        LlvmApi.BuildCondBr(builder, fill, fillBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, fillBlock);
        LlvmApi.BuildMemSet(builder,
            LlvmApi.BuildIntToPtr(builder, cursor, state.I8Ptr, "arena_poison_ptr"),
            LlvmApi.ConstInt(state.I8, ArenaPoisonByte, 0),
            LlvmApi.BuildSub(builder, top, cursor, "arena_poison_size"),
            1);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);

        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        LlvmApi.SetCurrentDebugLocation2(builder, savedLocation);
        return fn;
    }
}
