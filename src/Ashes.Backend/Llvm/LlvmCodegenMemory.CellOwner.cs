using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

// Reference counts are plain words, and a program that starts worker threads lets one thread read
// cells another allocated: a worker is handed its parent's closure by address, and the workers of a
// queue read each other's recorded results. Such a program follows one rule: a thread writes only
// the headers of cells it allocated, and every other thread's cell is immortal to it. A retain or a
// release of such a cell does nothing, it is never unique, never freed and never reused in place,
// and the representation test answers "not reference-counted" for it, so a consumer that must own
// it copies it.
//
// The owner is exact. The region is claimed in granules of 64 KiB by one atomic cursor, so a granule
// belongs to the one thread that claimed it; a table with one word per granule names that thread by
// the address of its free-list slot, written where the granule is claimed. A program that never
// forks has no table and none of the tests (GRC_NO_WORKEROWNERRULE leaves them out of one that does).
internal static partial class LlvmCodegen
{
    private const string CellOwnerTableName = "__ashes_rc_owner_table";
    private const int CellOwnerGranuleShift = 16;
    private const int CellOwnerEntryShift = 3;

    private static bool WorkerOwnerRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_WORKEROWNERRULE") is null;

    private static void AddCellOwnerGlobal(LlvmTargetContext target, LlvmTypeHandle i64, IrProgram program)
    {
        if (WorkerOwnerRuleEnabled && ProgramSpawnsParallelWorkers(program))
        {
            AddZeroInitializedI64Global(target, i64, CellOwnerTableName);
        }
    }

    private static bool HasCellOwners(LlvmCodegenState state)
        => LlvmApi.GetNamedGlobal(state.Target.Module, CellOwnerTableName).Ptr != 0;

    private static LlvmBasicBlockHandle AppendCellOwnerBlock(LlvmCodegenState state, string name)
        => LlvmApi.AppendBasicBlockInContext(state.Target.Context,
            LlvmApi.GetBasicBlockParent(LlvmApi.GetInsertBlock(state.Target.Builder)), name);

    // The word that names the running thread: the address of its free-list slot.
    private static LlvmValueHandle EmitCurrentCellOwner(LlvmCodegenState state, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        if (state.Flavor == LlvmCodegenFlavor.LinuxX64)
        {
            return LlvmApi.BuildAdd(builder, EmitReadTcbBaseFromGs(state),
                LlvmApi.ConstInt(state.I64, (ulong)TcbRcFreeListOffset, 0), name + "_owner");
        }

        if (IsWindowsFlavor(state.Flavor))
        {
            return LlvmApi.BuildAdd(builder, EmitReadTcbBaseFromTeb(state),
                LlvmApi.ConstInt(state.I64, (ulong)TcbRcFreeListOffset, 0), name + "_owner");
        }

        return LlvmApi.BuildPtrToInt(builder,
            LlvmApi.GetNamedGlobal(state.Target.Module, "__ashes_rc_free_list"), state.I64, name + "_owner");
    }

    // Reserves the table beside a region just granted, whose bounds are already stored. A table that
    // cannot be had leaves the program without a region: every cell then comes from an ordinary
    // mapping, and no worker is started (EmitCellOwnersAllowWorkers).
    private static void EmitReserveCellOwnerTable(LlvmCodegenState state, LlvmValueHandle regionSize, string name)
    {
        if (!HasCellOwners(state))
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle tableBytes = LlvmApi.BuildLShr(builder, regionSize,
            LlvmApi.ConstInt(state.I64, CellOwnerGranuleShift - CellOwnerEntryShift, 0), name + "_owner_table_bytes");
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle table;
        LlvmValueHandle failed;
        if (IsLinuxFlavor(state.Flavor))
        {
            table = EmitLinuxSyscall6(state, SyscallMmap,
                zero,
                tableBytes,
                LlvmApi.ConstInt(state.I64, (ulong)MmapProtReadWrite, 0),
                LlvmApi.ConstInt(state.I64, (ulong)(MmapPrivateAnonymous | MmapNoReserve), 0),
                LlvmApi.ConstInt(state.I64, unchecked((ulong)(-1L)), 1),
                zero,
                name + "_owner_table");
            failed = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt, table,
                LlvmApi.ConstInt(state.I64, unchecked((ulong)(-4096L)), 1), name + "_owner_table_failed");
        }
        else
        {
            table = EmitWindowsVirtualAlloc(state, zero, tableBytes, WindowsMemReserve, WindowsPageReadWrite, name + "_owner_table");
            failed = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, table, zero, name + "_owner_table_failed");
        }

        LlvmBasicBlockHandle failedBlock = AppendCellOwnerBlock(state, name + "_owner_table_none");
        LlvmBasicBlockHandle grantedBlock = AppendCellOwnerBlock(state, name + "_owner_table_granted");
        LlvmBasicBlockHandle doneBlock = AppendCellOwnerBlock(state, name + "_owner_table_done");
        LlvmApi.BuildCondBr(builder, failed, failedBlock, grantedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, failedBlock);
        LlvmApi.BuildStore(builder, zero, ReferenceCountedRegionGlobal(state, ReferenceCountedRegionBaseName));
        LlvmApi.BuildStore(builder, zero, ReferenceCountedRegionGlobal(state, ReferenceCountedRegionNextName));
        LlvmApi.BuildStore(builder, zero, ReferenceCountedRegionGlobal(state, ReferenceCountedRegionEndName));
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, grantedBlock);
        LlvmApi.BuildStore(builder, table, LlvmApi.GetNamedGlobal(state.Target.Module, CellOwnerTableName));
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
    }

    // The address of the table's word for the granule holding `address`, which lies in the region.
    private static LlvmValueHandle EmitCellOwnerEntryAddress(LlvmCodegenState state, LlvmValueHandle address, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle regionBase = LlvmApi.BuildLoad2(builder, state.I64,
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionBaseName), name + "_owner_region_base");
        LlvmValueHandle table = LlvmApi.BuildLoad2(builder, state.I64,
            LlvmApi.GetNamedGlobal(state.Target.Module, CellOwnerTableName), name + "_owner_table");
        LlvmValueHandle granule = LlvmApi.BuildLShr(builder,
            LlvmApi.BuildSub(builder, address, regionBase, name + "_owner_offset"),
            LlvmApi.ConstInt(state.I64, CellOwnerGranuleShift, 0), name + "_owner_granule");
        return LlvmApi.BuildAdd(builder, table,
            LlvmApi.BuildShl(builder, granule, LlvmApi.ConstInt(state.I64, CellOwnerEntryShift, 0), name + "_owner_entry_offset"),
            name + "_owner_entry");
    }

    // Names the running thread as the owner of the granules just claimed, `sizeBytes` of them from
    // `claimed`, before any cell in them exists. Windows commits the table's pages as they are needed.
    private static void EmitRecordCellOwner(LlvmCodegenState state, LlvmValueHandle claimed, LlvmValueHandle sizeBytes)
    {
        if (!HasCellOwners(state))
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle owner = EmitCurrentCellOwner(state, "rc_claim");
        LlvmValueHandle first = EmitCellOwnerEntryAddress(state, claimed, "rc_claim");
        LlvmValueHandle entriesBytes = LlvmApi.BuildLShr(builder, sizeBytes,
            LlvmApi.ConstInt(state.I64, CellOwnerGranuleShift - CellOwnerEntryShift, 0), "rc_claim_owner_bytes");
        LlvmValueHandle last = LlvmApi.BuildAdd(builder, first, entriesBytes, "rc_claim_owner_end");
        if (IsWindowsFlavor(state.Flavor))
        {
            EmitWindowsVirtualAlloc(state, first, entriesBytes, WindowsMemCommit, WindowsPageReadWrite, "rc_claim_owner_commit");
        }

        LlvmValueHandle cursorSlot = EmitEntryScratchSlot(state, state.I64, "rc_claim_owner_cursor");
        LlvmApi.BuildStore(builder, first, cursorSlot);
        LlvmBasicBlockHandle loopBlock = AppendCellOwnerBlock(state, "rc_claim_owner_loop");
        LlvmBasicBlockHandle bodyBlock = AppendCellOwnerBlock(state, "rc_claim_owner_body");
        LlvmBasicBlockHandle doneBlock = AppendCellOwnerBlock(state, "rc_claim_owner_done");
        LlvmApi.BuildBr(builder, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBlock);
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, cursorSlot, "rc_claim_owner_at");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, cursor, last, "rc_claim_owner_more"), bodyBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, bodyBlock);
        StoreMemory(state, cursor, 0, owner, "rc_claim_owner_store");
        LlvmApi.BuildStore(builder,
            LlvmApi.BuildAdd(builder, cursor, LlvmApi.ConstInt(state.I64, 1UL << CellOwnerEntryShift, 0), "rc_claim_owner_next"), cursorSlot);
        LlvmApi.BuildBr(builder, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
    }

    private static LlvmValueHandle EmitIsInReferenceCountedRegion(LlvmCodegenState state, LlvmValueHandle address, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle regionBase = LlvmApi.BuildLoad2(builder, state.I64,
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionBaseName), name + "_base");
        LlvmValueHandle regionEnd = LlvmApi.BuildLoad2(builder, state.I64,
            ReferenceCountedRegionGlobal(state, ReferenceCountedRegionEndName), name + "_end");
        return LlvmApi.BuildAnd(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Uge, address, regionBase, name + "_above"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, address, regionEnd, name + "_below"),
            name + "_inside");
    }

    // Branches on whose cell `address` is: to `foreignBlock` for a cell in the region that another
    // thread allocated, to `ownBlock` for one of the running thread's, and to `outsideBlock` for an
    // address outside the region. Without the rule everything in the region is the thread's own.
    private static void EmitBranchOnCellOwner(
        LlvmCodegenState state,
        LlvmValueHandle address,
        (LlvmBasicBlockHandle Own, LlvmBasicBlockHandle Foreign, LlvmBasicBlockHandle Outside) targets,
        string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle inside = EmitIsInReferenceCountedRegion(state, address, name);
        if (!HasCellOwners(state))
        {
            LlvmApi.BuildCondBr(builder, inside, targets.Own, targets.Outside);
            return;
        }

        LlvmBasicBlockHandle insideBlock = AppendCellOwnerBlock(state, name + "_owner_lookup");
        LlvmApi.BuildCondBr(builder, inside, insideBlock, targets.Outside);

        LlvmApi.PositionBuilderAtEnd(builder, insideBlock);
        LlvmValueHandle entry = LoadMemory(state, EmitCellOwnerEntryAddress(state, address, name), 0, name + "_owner_word");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, entry, EmitCurrentCellOwner(state, name), name + "_owner_is_this_thread"),
            targets.Own, targets.Foreign);
    }

    // The count word the caller acts on: the cell's own, or the immortal sentinel for a cell another
    // thread allocated, whose header is not read. A retain or a release then leaves the cell alone,
    // and it is never the last reference nor unique.
    private static LlvmValueHandle EmitLoadOwnedReferenceCount(LlvmCodegenState state, LlvmValueHandle allocationBase, string name)
    {
        if (!HasCellOwners(state))
        {
            return LoadMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes, name);
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle countSlot = EmitEntryScratchSlot(state, state.I64, name + "_slot");
        LlvmBasicBlockHandle readBlock = AppendCellOwnerBlock(state, name + "_read");
        LlvmBasicBlockHandle foreignBlock = AppendCellOwnerBlock(state, name + "_foreign");
        LlvmBasicBlockHandle doneBlock = AppendCellOwnerBlock(state, name + "_known");
        EmitBranchOnCellOwner(state, allocationBase, (readBlock, foreignBlock, readBlock), name);

        LlvmApi.PositionBuilderAtEnd(builder, readBlock);
        LlvmApi.BuildStore(builder,
            LoadMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes, name + "_own"), countSlot);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, foreignBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, RuntimeRcImmortalSentinel, 0), countSlot);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, countSlot, name);
    }

    // 1 for a cell in the region that the running thread allocated, 0 for anything else.
    private static LlvmValueHandle EmitIsOwnReferenceCounted(LlvmCodegenState state, LlvmValueHandle address, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle answerSlot = EmitEntryScratchSlot(state, state.I64, name + "_slot");
        LlvmBasicBlockHandle ownBlock = AppendCellOwnerBlock(state, name + "_own");
        LlvmBasicBlockHandle otherBlock = AppendCellOwnerBlock(state, name + "_other");
        LlvmBasicBlockHandle doneBlock = AppendCellOwnerBlock(state, name + "_answered");
        EmitBranchOnCellOwner(state, address, (ownBlock, otherBlock, otherBlock), name);

        LlvmApi.PositionBuilderAtEnd(builder, ownBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 1, 0), answerSlot);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, otherBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), answerSlot);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, answerSlot, name);
    }

    // A word one thread fills in once for all of them (the cache of an immortal cell): the store
    // makes everything written before it visible to a thread that reads the word. x64 orders
    // stores already; arm64 needs the release store and the acquire load. Two threads may both
    // find the word empty and each publish a finished cell, one of which is then never used.
    private static void EmitPublishWord(LlvmCodegenState state, LlvmValueHandle value, LlvmValueHandle slot, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        if (!HasCellOwners(state) || !IsArm64Flavor(state.Flavor))
        {
            LlvmApi.BuildStore(builder, value, slot);
            return;
        }

        LlvmTypeHandle storeType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64, state.I64]);
        LlvmApi.BuildCall2(builder, storeType,
            LlvmApi.GetInlineAsm(storeType, "stlr $0, [$1]", "r,r,~{memory}", true, false),
            [value, LlvmApi.BuildPtrToInt(builder, slot, state.I64, name + "_address")], string.Empty);
    }

    private static LlvmValueHandle EmitLoadPublishedWord(LlvmCodegenState state, LlvmValueHandle slot, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        if (!HasCellOwners(state) || !IsArm64Flavor(state.Flavor))
        {
            return LlvmApi.BuildLoad2(builder, state.I64, slot, name);
        }

        LlvmTypeHandle loadType = LlvmApi.FunctionType(state.I64, [state.I64]);
        return LlvmApi.BuildCall2(builder, loadType,
            LlvmApi.GetInlineAsm(loadType, "ldar $0, [$1]", "=r,r,~{memory}", true, false),
            [LlvmApi.BuildPtrToInt(builder, slot, state.I64, name + "_address")], name);
    }

    private static LlvmValueHandle EmitRepresentationTest(LlvmCodegenState state, LlvmValueHandle value, bool anyThread, string name)
        => anyThread || !HasCellOwners(state)
            ? EmitIsReferenceCounted(state, value, name)
            : EmitIsOwnReferenceCounted(state, NormalizeToI64(state, value), name);

    // A worker is started only while the region and its table exist: a cell from an ordinary
    // mapping has no owner word, so two threads could not tell whose it is.
    private static LlvmValueHandle EmitCellOwnersAllowWorkers(LlvmCodegenState state, LlvmValueHandle canSpawn, string name)
    {
        if (!HasCellOwners(state))
        {
            return canSpawn;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle table = LlvmApi.BuildLoad2(builder, state.I64,
            LlvmApi.GetNamedGlobal(state.Target.Module, CellOwnerTableName), name + "_owner_table");
        return LlvmApi.BuildAnd(builder, canSpawn,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, table, LlvmApi.ConstInt(state.I64, 0, 0), name + "_owner_table_exists"),
            name + "_with_owners");
    }
}
