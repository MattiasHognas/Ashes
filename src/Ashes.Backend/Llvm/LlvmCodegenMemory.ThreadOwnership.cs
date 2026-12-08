using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

// Counts are plain words, written without synchronization, so a counted cell may only be counted by
// the thread that allocated it. A program that starts Ashes.Task.Parallel workers records, for every
// 64 KiB granule of the counted region, which thread claimed it: the address of that thread's
// free-list slot, unique among live threads. A cell of another thread is then treated as immortal
// by the count operations (a retain or release does nothing, it is never unique), and the
// representation test answers "not reference-counted" for it, so a consumer that must own it copies
// it. A worker borrows the parent's values this way, and the join copies the worker's result out of
// the worker's cells instead of sharing them.
//
// The table is reserved beside the region (one word per granule, committed only where written), is
// written by the claiming thread when it claims a stretch, and is cleared when a stretch is
// decommitted: the region never hands an address out twice, and a cleared word can never equal a
// live thread's slot address. Linux only; elsewhere there is no region and worker code keeps general
// reference counting off.
internal static partial class LlvmCodegen
{
    private const string ReferenceCountedOwnerTableName = "__ashes_rc_owner_table";
    private const string ReferenceCountedOwnerNoneName = "__ashes_rc_owner_none";
    private const int ReferenceCountedGranuleShift = 16;
    private const string ReferenceCountedOwnerCheckName = "__ashes_rc_owner_check";

    // Per-thread "check owners" word: the TCB word at this offset on linux-x64 (read through GS),
    // a thread-local global on linux-arm64. Nonzero on a worker for its whole life, and on a thread
    // from the join of a fork (or the start of a queued reduce) until its cleanup, while it may hold
    // another thread's cells. Zero otherwise: every counted cell such a thread can reach is its own.
    private const int TcbOwnerCheckOffset = 80;

    private static bool OwnerTestGateEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNERTESTGATE") is null;

    private static bool WorkerGeneralRcEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_WORKERGENERALRC") is null;

    private static void AddReferenceCountedOwnerGlobals(LlvmTargetContext target, LlvmTypeHandle i64, IrProgram program, LlvmCodegenFlavor flavor)
    {
        if (IsLinuxFlavor(flavor) && WorkerGeneralRcEnabled && ProgramSpawnsParallelWorkers(program))
        {
            AddZeroInitializedI64Global(target, i64, ReferenceCountedOwnerTableName);
            AddZeroInitializedI64Global(target, i64, ReferenceCountedOwnerNoneName);

            target.OwnerTestFreeFunctions = OwnerTestGateEnabled ? OwnerTestFreeFunctionLabels(program) : null;
        }
    }

    private static void AddReferenceCountedOwnerCheckGlobal(LlvmTargetContext target, LlvmTypeHandle i64, LlvmCodegenFlavor flavor)
    {
        if (LlvmApi.GetNamedGlobal(target.Module, ReferenceCountedOwnerTableName).Ptr == 0)
        {
            return;
        }

        LlvmValueHandle check = AddZeroInitializedI64Global(target, i64, ReferenceCountedOwnerCheckName);
        if (flavor == LlvmCodegenFlavor.LinuxArm64)
        {
            LlvmApi.SetThreadLocal(check, 1);
        }
    }

    // The functions whose count operations need no owner test: they never run on a worker and
    // hold no worker result. A function that forks or starts a queued reduce copies the worker's
    // result after the join, so it and everything it names keep the test, as do the functions a
    // worker may run.
    private static HashSet<string> OwnerTestFreeFunctionLabels(IrProgram program)
    {
        IReadOnlySet<string> tested = IrOptimizer.ParallelWorkerFunctionLabels(program);
        var free = new HashSet<string>(StringComparer.Ordinal);
        foreach (IrFunction function in program.Functions.Append(program.EntryFunction))
        {
            if (!tested.Contains(function.Label))
            {
                free.Add(function.Label);
            }
        }

        return free;
    }

    // True when the function being emitted is an IR function that needs no owner test. Runtime
    // helpers (droppers, normalizers, copies) are shared by all threads and are never in the set.
    private static bool OwnerTestSkipped(LlvmCodegenState state)
    {
        if (state.Target.OwnerTestFreeFunctions is not { } free)
        {
            return false;
        }

        LlvmValueHandle function = LlvmApi.GetBasicBlockParent(LlvmApi.GetInsertBlock(state.Target.Builder));
        return free.Contains(LlvmApi.GetValueName(function));
    }

    private static LlvmValueHandle OwnerCheckWordPointer(LlvmCodegenState state)
    {
        if (state.Flavor == LlvmCodegenFlavor.LinuxX64)
        {
            LlvmTypeHandle gsPointer = LlvmApi.PointerTypeInContext(state.Target.Context, 256);
            return LlvmApi.BuildIntToPtr(state.Target.Builder,
                LlvmApi.ConstInt(state.I64, TcbOwnerCheckOffset, 0), gsPointer, "rc_owner_check_ptr");
        }

        return LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedOwnerCheckName);
    }

    /// <summary>A worker tests the owner of every counted cell for its whole life.</summary>
    private static void EmitMarkWorkerThread(LlvmCodegenState state)
    {
        if (ThreadOwnershipActive(state))
        {
            LlvmApi.BuildStore(state.Target.Builder, LlvmApi.ConstInt(state.I64, 1, 0), OwnerCheckWordPointer(state));
        }
    }

    /// <summary>Adds <paramref name="delta"/> to this thread's check-owners word.</summary>
    private static void EmitAdjustOwnerCheck(LlvmCodegenState state, long delta, string name)
    {
        if (!ThreadOwnershipActive(state))
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle pointer = OwnerCheckWordPointer(state);
        LlvmValueHandle word = LlvmApi.BuildLoad2(builder, state.I64, pointer, name + "_owner_check");
        LlvmApi.BuildStore(builder,
            LlvmApi.BuildAdd(builder, word, LlvmApi.ConstInt(state.I64, unchecked((ulong)delta), 1), name + "_owner_check_next"),
            pointer);
    }

    /// <summary>
    /// Selects between the count as it is (this thread owns every cell it can reach) and the owner
    /// test <paramref name="tested"/> builds, which runs only when the check-owners word is set.
    /// </summary>
    private static LlvmValueHandle EmitGuardedOwnerTest(LlvmCodegenState state, LlvmValueHandle ownValue, Func<LlvmValueHandle> tested, string name)
    {
        if (OwnerTestSkipped(state))
        {
            return ownValue;
        }

        if (!OwnerTestGateEnabled)
        {
            return tested();
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle slot = EmitEntryScratchSlot(state, state.I64, name + "_owner_result");
        LlvmApi.BuildStore(builder, ownValue, slot);
        LlvmValueHandle check = LlvmApi.BuildLoad2(builder, state.I64, OwnerCheckWordPointer(state), name + "_owner_check");
        LlvmValueHandle function = LlvmApi.GetBasicBlockParent(LlvmApi.GetInsertBlock(builder));
        LlvmBasicBlockHandle testBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, name + "_owner_tested");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, name + "_owner_known");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, check, LlvmApi.ConstInt(state.I64, 0, 0), name + "_owner_unchecked"),
            doneBlock, testBlock);
        LlvmApi.PositionBuilderAtEnd(builder, testBlock);
        LlvmApi.BuildStore(builder, tested(), slot);
        LlvmApi.BuildBr(builder, doneBlock);
        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, slot, name + "_owner_value");
    }

    private static bool ThreadOwnershipActive(LlvmCodegenState state)
        => LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedOwnerTableName).Ptr != 0;

    // A thread's identity is its control block on linux-x64 (GS points at it for the thread's whole
    // life, so the read carries no memory clobber and folds within a function) and the address of
    // its thread-local free-list slot on linux-arm64. Both are unique among live threads and read
    // the same in every function, runtime helpers included.
    private static LlvmValueHandle EmitThreadOwnerIdentity(LlvmCodegenState state)
    {
        if (state.Flavor == LlvmCodegenFlavor.LinuxX64)
        {
            LlvmTypeHandle readType = LlvmApi.FunctionType(state.I64, []);
            LlvmValueHandle read = LlvmApi.GetInlineAsm(readType, "movq %gs:0, $0", "=r", false, false);
            return LlvmApi.BuildCall2(state.Target.Builder, readType, read, [], "rc_owner_me");
        }

        return LlvmApi.BuildPtrToInt(state.Target.Builder,
            LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_rc_free_list"), state.I64, "rc_owner_me");
    }

    private static LlvmValueHandle EmitOwnerIdentityOrZero(LlvmCodegenState state)
        => ThreadOwnershipActive(state) ? EmitThreadOwnerIdentity(state) : LlvmApi.ConstInt(state.I64, 0, 0);

    /// <summary>
    /// Reserves the owner table once the region is reserved. Without a table the region is made
    /// empty, so every cell answers "not own" and nothing is ever counted across threads.
    /// </summary>
    private static void EmitReserveReferenceCountedOwnerTable(LlvmCodegenState state)
    {
        if (!ThreadOwnershipActive(state))
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle regionBase = LlvmApi.BuildLoad2(builder, state.I64,
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionBaseName), "rc_owner_region_base");
        LlvmValueHandle regionEnd = LlvmApi.BuildLoad2(builder, state.I64,
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionEndName), "rc_owner_region_end");
        LlvmValueHandle granules = LlvmApi.BuildLShr(builder,
            LlvmApi.BuildSub(builder, regionEnd, regionBase, "rc_owner_region_size"),
            LlvmApi.ConstInt(state.I64, ReferenceCountedGranuleShift, 0), "rc_owner_granules");
        LlvmValueHandle tableBytes = LlvmApi.BuildAdd(builder,
            LlvmApi.BuildShl(builder, granules, LlvmApi.ConstInt(state.I64, 3, 0), "rc_owner_table_words"),
            LlvmApi.ConstInt(state.I64, ReferenceCountedRegionGranule, 0), "rc_owner_table_bytes");
        LlvmValueHandle mapped = EmitLinuxSyscall6(state, SyscallMmap,
            LlvmApi.ConstInt(state.I64, 0, 0),
            tableBytes,
            LlvmApi.ConstInt(state.I64, (ulong)MmapProtReadWrite, 0),
            LlvmApi.ConstInt(state.I64, (ulong)(MmapPrivateAnonymous | MmapNoReserve), 0),
            LlvmApi.ConstInt(state.I64, unchecked((ulong)(-1L)), 1),
            LlvmApi.ConstInt(state.I64, 0, 0),
            "rc_owner_table_reserve");
        LlvmValueHandle failed = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt, mapped,
            LlvmApi.ConstInt(state.I64, unchecked((ulong)(-4096L)), 1), "rc_owner_table_failed");
        LlvmValueHandle none = LlvmApi.BuildPtrToInt(builder,
            LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedOwnerNoneName), state.I64, "rc_owner_none");
        LlvmApi.BuildStore(builder, LlvmApi.BuildSelect(builder, failed, none, mapped, "rc_owner_table"),
            LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedOwnerTableName));
        LlvmApi.BuildStore(builder, LlvmApi.BuildSelect(builder, failed, regionBase, regionEnd, "rc_owner_region_end_kept"),
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionEndName));
    }

    /// <summary>Writes <paramref name="owner"/> into the table word of every granule of a stretch.</summary>
    private static void EmitWriteReferenceCountedOwners(LlvmCodegenState state, LlvmValueHandle start, LlvmValueHandle roundedSize, LlvmValueHandle owner, string prefix)
    {
        if (!ThreadOwnershipActive(state))
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        start = NormalizeToI64(state, start);
        LlvmValueHandle regionBase = LlvmApi.BuildLoad2(builder, state.I64,
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionBaseName), prefix + "_owner_base");
        LlvmValueHandle table = LlvmApi.BuildLoad2(builder, state.I64,
            LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedOwnerTableName), prefix + "_owner_table");
        LlvmValueHandle shift = LlvmApi.ConstInt(state.I64, ReferenceCountedGranuleShift, 0);
        LlvmValueHandle first = LlvmApi.BuildLShr(builder, LlvmApi.BuildSub(builder, start, regionBase, prefix + "_owner_off"), shift, prefix + "_owner_first");
        LlvmValueHandle count = LlvmApi.BuildLShr(builder, roundedSize, shift, prefix + "_owner_count");
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_owner_index");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmValueHandle function = LlvmApi.GetBasicBlockParent(LlvmApi.GetInsertBlock(builder));
        LlvmBasicBlockHandle testBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, prefix + "_owner_test");
        LlvmBasicBlockHandle writeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, prefix + "_owner_write");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, prefix + "_owner_done");
        LlvmApi.BuildBr(builder, testBlock);

        LlvmApi.PositionBuilderAtEnd(builder, testBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, prefix + "_owner_i");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, index, count, prefix + "_owner_more"), writeBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, writeBlock);
        LlvmValueHandle word = LlvmApi.BuildAdd(builder, table,
            LlvmApi.BuildShl(builder, LlvmApi.BuildAdd(builder, first, index, prefix + "_owner_granule"),
                LlvmApi.ConstInt(state.I64, 3, 0), prefix + "_owner_word_off"), prefix + "_owner_word");
        StoreMemory(state, word, 0, owner, prefix + "_owner_store");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_owner_next"), indexSlot);
        LlvmApi.BuildBr(builder, testBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
    }

    /// <summary>
    /// The table word for <paramref name="address"/> and whether the address lies in the region. An
    /// address outside it reads the table's first word, which is never the immortal sentinel.
    /// </summary>
    private static (LlvmValueHandle Inside, LlvmValueHandle Owner, LlvmValueHandle Table) EmitLoadReferenceCountedOwner(LlvmCodegenState state, LlvmValueHandle address, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle regionBase = LlvmApi.BuildLoad2(builder, state.I64,
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionBaseName), name + "_owner_base");
        LlvmValueHandle regionEnd = LlvmApi.BuildLoad2(builder, state.I64,
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionEndName), name + "_owner_end");
        LlvmValueHandle inside = LlvmApi.BuildAnd(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge, address, regionBase, name + "_owner_above"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, address, regionEnd, name + "_owner_below"),
            name + "_owner_inside");
        LlvmValueHandle granule = LlvmApi.BuildLShr(builder,
            LlvmApi.BuildSub(builder, address, regionBase, name + "_owner_off"),
            LlvmApi.ConstInt(state.I64, ReferenceCountedGranuleShift, 0), name + "_owner_granule");
        LlvmValueHandle index = LlvmApi.BuildSelect(builder, inside, granule, LlvmApi.ConstInt(state.I64, 0, 0), name + "_owner_index");
        LlvmValueHandle table = LlvmApi.BuildLoad2(builder, state.I64,
            LlvmApi.GetNamedGlobal(state.Target.Module, ReferenceCountedOwnerTableName), name + "_owner_table");
        LlvmValueHandle word = LlvmApi.BuildAdd(builder, table,
            LlvmApi.BuildShl(builder, index, LlvmApi.ConstInt(state.I64, 3, 0), name + "_owner_word_off"), name + "_owner_word");
        return (inside, LoadMemory(state, word, 0, name + "_owner"), table);
    }

    /// <summary>
    /// The count of a counted cell as this thread may use it: the header's count for a cell of its
    /// own, the immortal sentinel for another thread's.
    /// </summary>
    private static LlvmValueHandle EmitThreadVisibleCount(LlvmCodegenState state, LlvmValueHandle allocationBase, LlvmValueHandle count, string name)
        => ThreadOwnershipActive(state)
            ? EmitGuardedOwnerTest(state, count, () => EmitTestedVisibleCount(state, allocationBase, count, name), name)
            : count;

    private static LlvmValueHandle EmitTestedVisibleCount(LlvmCodegenState state, LlvmValueHandle allocationBase, LlvmValueHandle count, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        (LlvmValueHandle inside, LlvmValueHandle owner, _) = EmitLoadReferenceCountedOwner(state, NormalizeToI64(state, allocationBase), name);
        LlvmValueHandle own = LlvmApi.BuildAnd(builder, inside,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, owner, EmitThreadOwnerIdentity(state), name + "_owner_is_me"),
            name + "_own");
        return LlvmApi.BuildSelect(builder, own, count,
            LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), name + "_visible_count");
    }

    /// <summary>
    /// The representation test as code may act on it: 1 for a counted cell of this thread or an
    /// immortal one (both may be shared by reference), 0 for anything else, another thread's counted
    /// cells included.
    /// </summary>
    private static LlvmValueHandle EmitIsReferenceCountedHere(LlvmCodegenState state, LlvmValueHandle value, string name)
        => ThreadOwnershipActive(state)
            ? EmitGuardedOwnerTest(state, EmitIsReferenceCounted(state, value, name + "_plain"),
                () => EmitTestedIsReferenceCountedHere(state, value, name), name)
            : EmitIsReferenceCounted(state, value, name);

    private static LlvmValueHandle EmitTestedIsReferenceCountedHere(LlvmCodegenState state, LlvmValueHandle value, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle address = NormalizeToI64(state, value);
        (LlvmValueHandle inside, LlvmValueHandle owner, LlvmValueHandle table) = EmitLoadReferenceCountedOwner(state, address, name);
        LlvmValueHandle headerAddress = LlvmApi.BuildSelect(builder, inside,
            LlvmApi.BuildSub(builder, address, LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), name + "_header"),
            table, name + "_count_address");
        LlvmValueHandle count = LoadMemory(state, headerAddress, HeapLayouts.RcHeader.ReferenceCountOffsetBytes, name + "_count");
        LlvmValueHandle shareable = LlvmApi.BuildOr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, owner, EmitThreadOwnerIdentity(state), name + "_owner_is_me"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count, LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), name + "_immortal"),
            name + "_shareable");
        return LlvmApi.BuildZExt(builder, LlvmApi.BuildAnd(builder, inside, shareable, name + "_here"), state.I64, name);
    }
}
