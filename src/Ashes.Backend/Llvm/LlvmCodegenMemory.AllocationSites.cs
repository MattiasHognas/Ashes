using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

/// <summary>
/// Allocation sites (compiling with ASHES_RC_SITES=1): every reference-counted block records the
/// function that allocated it, so a dump of the reference-counted region at exit can attribute each
/// live cell to its allocating function through the link map (<c>ASHES_LINK_MAP</c>). The block
/// gets a 16-byte prefix in front of its header, laid out as the self-hosted backend lays out its
/// blocks: the block's total size, then the site word. The site is the allocating function's own
/// address; inside a copy routine called from another function (a normalizer, a string copy or
/// concatenation helper) it packs the routine's address above the calling function's, which the
/// routine's caller stores in <c>__ashes_rc_site_caller</c> around the call. A block's prefix, header
/// and payload are 16-byte aligned, so the census tools read the region as they read the
/// self-hosted backend's. Without the switch nothing here emits anything.
/// </summary>
internal static partial class LlvmCodegen
{
    private const string ReferenceCountedSiteCallerName = "__ashes_rc_site_caller";
    private const int AllocationSitePrefixBytes = 16;
    private const int AllocationSiteWordOffsetBytes = -8;
    private const int AllocationSiteSizeWordOffsetBytes = -16;

    // ASHES_RC_SITES=callers attributes through every known call instead, to the immediate caller:
    // each call records the calling function, so an allocation names the function it happened in and
    // the function that called that one, which tells the callers of a shared library function apart.
    private static bool AllocationSiteCallersEnabled
        => string.Equals(Environment.GetEnvironmentVariable("ASHES_RC_SITES"), "callers", StringComparison.Ordinal);

    private static bool AllocationSitesEnabled
        => string.Equals(Environment.GetEnvironmentVariable("ASHES_RC_SITES"), "1", StringComparison.Ordinal)
            || AllocationSiteCallersEnabled;

    private static void AddAllocationSiteGlobal(LlvmTargetContext target, LlvmTypeHandle i64)
    {
        if (AllocationSitesEnabled)
        {
            AddZeroInitializedI64Global(target, i64, ReferenceCountedSiteCallerName);
        }
    }

    // A block's header-plus-payload size rounded to a multiple of 16, so every block the region
    // hands out stays 16-byte aligned behind its prefix.
    private static int AllocationSiteAlignedSize(int allocationSizeBytes)
        => AllocationSitesEnabled ? (allocationSizeBytes + 15) & ~15 : allocationSizeBytes;

    private static LlvmValueHandle AllocationSiteAlignedSize(LlvmCodegenState state, LlvmValueHandle allocationSize, string name)
    {
        if (!AllocationSitesEnabled)
        {
            return allocationSize;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        return LlvmApi.BuildAnd(builder,
            LlvmApi.BuildAdd(builder, allocationSize, LlvmApi.ConstInt(state.I64, 15, 0), name + "_site_size_up"),
            LlvmApi.ConstInt(state.I64, ~15UL, 0), name + "_site_size");
    }

    // A fresh block from the reference-counted heap's bump chunk. The chunk's cursor sits 8 bytes
    // past a 16-byte boundary (behind the chunk's own header word, every block size being a multiple
    // of 16), so the block's prefix starts 8 bytes past the cursor; the chunk is asked for those 8
    // bytes too, so the last block of a chunk stays inside it. Returns the header address.
    private static LlvmValueHandle EmitAllocationSiteFreshSmall(LlvmCodegenState state, LlvmValueHandle allocationSize, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle blockSize = LlvmApi.BuildAdd(builder, allocationSize,
            LlvmApi.ConstInt(state.I64, AllocationSitePrefixBytes, 0), name + "_site_block_size");
        EmitHeapEnsureSpace(state,
            LlvmApi.BuildAdd(builder, blockSize, LlvmApi.ConstInt(state.I64, 8, 0), name + "_site_needed"),
            state.RcArenaCursorSlot, state.RcArenaEndSlot);
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, state.RcArenaCursorSlot, name + "_site_cursor");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, cursor, blockSize, name + "_site_cursor_next"), state.RcArenaCursorSlot);
        LlvmValueHandle start = LlvmApi.BuildAdd(builder, cursor, LlvmApi.ConstInt(state.I64, 8, 0), name + "_site_start");
        return EmitAllocationSitePrefix(state, start, blockSize, name);
    }

    // A fresh large block, mapped on its own: the prefix starts the mapping.
    private static LlvmValueHandle EmitAllocationSiteFreshLarge(LlvmCodegenState state, LlvmValueHandle allocationSize, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle blockSize = LlvmApi.BuildAdd(builder, allocationSize,
            LlvmApi.ConstInt(state.I64, AllocationSitePrefixBytes, 0), name + "_site_large_size");
        LlvmValueHandle start = EmitAllocateReferenceCountedOsMemory(state, blockSize, name + "_os");
        return EmitAllocationSitePrefix(state, start, blockSize, name);
    }

    private static LlvmValueHandle EmitAllocationSitePrefix(LlvmCodegenState state, LlvmValueHandle start, LlvmValueHandle blockSize, string name)
    {
        StoreMemory(state, start, 0, blockSize, name + "_site_block_bytes");
        return LlvmApi.BuildAdd(state.Target.Builder, start,
            LlvmApi.ConstInt(state.I64, AllocationSitePrefixBytes, 0), name + "_site_header");
    }

    // A large block's mapping, as a release gives it back: the prefix is part of it.
    private static (LlvmValueHandle Base, LlvmValueHandle Size) AllocationSiteLargeMapping(LlvmCodegenState state, LlvmValueHandle allocationBase, LlvmValueHandle allocationSize)
    {
        if (!AllocationSitesEnabled)
        {
            return (allocationBase, allocationSize);
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle prefix = LlvmApi.ConstInt(state.I64, AllocationSitePrefixBytes, 0);
        return (LlvmApi.BuildSub(builder, allocationBase, prefix, "rc_drop_site_base"),
            LlvmApi.BuildAdd(builder, allocationSize, prefix, "rc_drop_site_size"));
    }

    // Writes the block's site word: the allocating function, packed under the routine's caller when
    // one is recorded.
    private static void EmitRecordAllocationSite(LlvmCodegenState state, LlvmValueHandle allocationBase, string name)
    {
        if (!AllocationSitesEnabled)
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle own = LlvmApi.BuildPtrToInt(builder, state.Function, state.I64, name + "_site_own");
        LlvmValueHandle caller = LlvmApi.BuildLoad2(builder, state.I64,
            LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedSiteCallerName), name + "_site_caller");
        LlvmValueHandle packed = LlvmApi.BuildOr(builder,
            LlvmApi.BuildShl(builder, own, LlvmApi.ConstInt(state.I64, 32, 0), name + "_site_high"),
            caller, name + "_site_packed");
        LlvmValueHandle inRoutine = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, caller,
            LlvmApi.ConstInt(state.I64, 0, 0), name + "_site_in_routine");
        LlvmValueHandle site = LlvmApi.BuildSelect(builder, inRoutine, packed, own, name + "_site");
        StoreMemory(state, allocationBase, AllocationSiteWordOffsetBytes, site, name + "_site_store");
    }

    /// <summary>
    /// A call to a copy routine from the function being emitted: the routine's allocations name
    /// this function as their caller, unless an outer routine already recorded its own caller,
    /// which is restored after the call.
    /// </summary>
    private static T EmitSiteAttributedCall<T>(LlvmCodegenState state, Func<T> emitCall)
    {
        if (!AllocationSitesEnabled)
        {
            return emitCall();
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle global = LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedSiteCallerName);
        LlvmValueHandle saved = LlvmApi.BuildLoad2(builder, state.I64, global, "rc_site_saved_caller");
        LlvmValueHandle own = LlvmApi.BuildPtrToInt(builder, state.Function, state.I64, "rc_site_own_caller");
        LlvmValueHandle outermost = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, saved,
            LlvmApi.ConstInt(state.I64, 0, 0), "rc_site_outermost");
        LlvmApi.BuildStore(builder, AllocationSiteCallersEnabled ? own : LlvmApi.BuildSelect(builder, outermost, own, saved, "rc_site_caller_word"), global);
        T result = emitCall();
        LlvmApi.BuildStore(state.Target.Builder, saved, global);
        return result;
    }

    // The size word of a block's header: what the release reads back to find the block's free-list
    // bin. With allocation sites the header holds the payload size, as the self-hosted backend's
    // does, so the census reads one layout; the release adds the header back.
    private static LlvmValueHandle AllocationSiteHeaderSizeWord(LlvmCodegenState state, LlvmValueHandle allocationSize, string name)
        => AllocationSitesEnabled
            ? LlvmApi.BuildSub(state.Target.Builder, allocationSize,
                LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), name + "_site_payload_size")
            : allocationSize;

    private static LlvmValueHandle AllocationSiteSizeFromHeaderWord(LlvmCodegenState state, LlvmValueHandle headerWord, string name)
        => AllocationSitesEnabled
            ? LlvmApi.BuildAdd(state.Target.Builder, headerWord,
                LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), name + "_site_allocation_size")
            : headerWord;
}

internal static partial class LlvmCodegen
{
    // A function's call to itself keeps the caller word its own caller recorded, so a recursive
    // routine's allocations still name the function that called the routine.
    private static bool CallsItself(LlvmCodegenState state, string label)
        => state.LiftedFunctions.TryGetValue(label, out LlvmValueHandle callee) && callee.Ptr == state.Function.Ptr;

    // A known call, attributed to the calling function when it calls a normalizer with allocation
    // sites on; a fused tail call has no point after it to restore the caller word, so it is not.
    private static LlvmValueHandle EmitCallKnownWithSite(LlvmCodegenState state, IrInst.CallKnown callKnown, LlvmTailCallKind tailCallKind)
    {
        LlvmValueHandle EmitCall() => EmitCallKnown(state, callKnown.FuncLabel, LoadTemp(state, callKnown.EnvTemp), LoadTemp(state, callKnown.ArgTemp),
            LoadRuntimeManagedArgumentFlag(state, callKnown.RuntimeManagedArgumentFlagTemp),
            tailCallKind: tailCallKind);

        return tailCallKind is not (LlvmTailCallKind.Tail or LlvmTailCallKind.MustTail)
            && (AllocationSiteCallersEnabled
                ? !CallsItself(state, callKnown.FuncLabel)
                : callKnown.FuncLabel.StartsWith("__rcnorm_", StringComparison.Ordinal))
            ? EmitSiteAttributedCall(state, EmitCall)
            : EmitCall();
    }
}
