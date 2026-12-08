using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

// Items of a queued reduce whose result type lowering gave a dropper stay counted in the cells of
// the thread that built them. A mapper or second combine stage that returns its result owned
// (closure bit 60) is called with ownership word 0 and the item's holder word names the calling
// thread; any other call asks for an arena result as before and leaves the holder 0. A merge only
// borrows its operands, and a promoted item moves its holder along with it. Once the caller has
// copied the merge root out it sets the root-copied word; every thread that drained then releases
// the items it holds, in its own identity, before it exits (the caller does so in the cleanup).
// A thread's release meets other threads' cells only as children it never counted, which the
// owner test leaves alone, so no count word is written by two threads.
internal static partial class LlvmCodegen
{
    private const string ParallelQueueReleaseHeldFnName = "__ashes_parallel_queue_release_held";

    /// <summary>The drain's per-thread holding state: whether items are held at all, the item
    /// dropper, this thread's identity, the holder words' base, the mapper's
    /// ownership word and whether it returns its result owned, and the slot carrying a merge task's
    /// holder to its publish.</summary>
    private readonly record struct QueueItemHolding(
        bool Active,
        LlvmValueHandle Dropper,
        LlvmValueHandle Me,
        LlvmValueHandle HoldersBase,
        LlvmValueHandle MapperWord,
        LlvmValueHandle MapperOwned,
        LlvmValueHandle MergeHolderSlot);

    private static bool QueueItemsHeldByProducer(LlvmTargetContext target)
        => LlvmApi.GetNamedGlobal(target.Module, ReferenceCountedOwnerTableName).Ptr != 0
            && Environment.GetEnvironmentVariable("GRC_NO_QUEUEITEMDROP") is null;

    /// <summary>The code address of the item dropper the start call passes, or 0.</summary>
    private static LlvmValueHandle QueueItemDropperAddress(LlvmCodegenState state, string? dropperLabel)
        => dropperLabel is not null && QueueItemsHeldByProducer(state.Target)
            ? LlvmApi.BuildPtrToInt(state.Target.Builder, state.LiftedFunctions[dropperLabel], state.I64, "parq_dropper_addr")
            : LlvmApi.ConstInt(state.I64, 0, 0);

    /// <summary>Entry-block part of the drain prologue for item holding.</summary>
    private static QueueItemHolding EmitQueueItemHoldingPrologue(LlvmCodegenState state, LlvmValueHandle desc, LlvmValueHandle mapper, LlvmValueHandle flagsBase, LlvmValueHandle itemBytes)
    {
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        if (!QueueItemsHeldByProducer(state.Target))
        {
            return new QueueItemHolding(false, zero, zero, zero, ParallelRightThunkOwnershipWord(state), default, default);
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        QueueItemHolding holding = new QueueItemHolding(true,
            LoadMemory(state, desc, ParallelQueueItemDropper, "parq_drain_dropper"),
            EmitThreadOwnerIdentity(state),
            LlvmApi.BuildAdd(builder, flagsBase, itemBytes, "parq_drain_holders"),
            zero, default,
            LlvmApi.BuildAlloca(builder, state.I64, "parq_merge_holder"));
        (LlvmValueHandle word, LlvmValueHandle owned) = EmitQueueCallOwnership(state, holding, mapper, "parq_drain_mapper");
        return holding with { MapperWord = word, MapperOwned = owned };
    }

    /// <summary>The ownership word for a call of <paramref name="closure"/> on an item, and whether
    /// the item is held: word 0 when the closure returns its result owned and items are dropped,
    /// the arena-result request otherwise.</summary>
    private static (LlvmValueHandle Word, LlvmValueHandle Owned) EmitQueueCallOwnership(LlvmCodegenState state, QueueItemHolding holding, LlvmValueHandle closure, string name)
    {
        LlvmValueHandle arenaWord = ParallelRightThunkOwnershipWord(state);
        if (!holding.Active)
        {
            return (arenaWord, default);
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle packed = LoadMemory(state, closure, 16, name + "_packed");
        LlvmValueHandle ownedBit = LlvmApi.BuildAnd(builder, packed, LlvmApi.ConstInt(state.I64, ClosureGeneralRcResultBit, 0), name + "_owned_bit");
        LlvmValueHandle owned = LlvmApi.BuildAnd(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, ownedBit, zero, name + "_returns_owned"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, holding.Dropper, zero, name + "_has_dropper"),
            name + "_owned");
        return (LlvmApi.BuildSelect(builder, owned, zero, arenaWord, name + "_word"), owned);
    }

    /// <summary>The holder of a call's result: this thread when the item is held, otherwise 0.</summary>
    private static LlvmValueHandle EmitQueueResultHolder(LlvmCodegenState state, QueueItemHolding holding, LlvmValueHandle owned, string name)
        => holding.Active
            ? LlvmApi.BuildSelect(state.Target.Builder, owned, holding.Me, LlvmApi.ConstInt(state.I64, 0, 0), name + "_holder")
            : LlvmApi.ConstInt(state.I64, 0, 0);

    private static void EmitStoreQueueItemHolder(LlvmCodegenState state, QueueItemHolding holding, LlvmValueHandle itemBytes, LlvmValueHandle holder, string name)
    {
        if (holding.Active)
        {
            StoreMemory(state, LlvmApi.BuildAdd(state.Target.Builder, holding.HoldersBase, itemBytes, name + "_holder_addr"), 0, holder, name + "_holder");
        }
    }

    private static void EmitSetQueueMergeHolder(LlvmCodegenState state, QueueItemHolding holding, LlvmValueHandle holder)
    {
        if (holding.Active)
        {
            LlvmApi.BuildStore(state.Target.Builder, holder, holding.MergeHolderSlot);
        }
    }

    /// <summary>A promoted item keeps its one reference: its holder moves to the output node.</summary>
    private static void EmitMoveQueueItemHolder(LlvmCodegenState state, QueueItemHolding holding, LlvmValueHandle leftItemBytes)
    {
        if (!holding.Active)
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle address = LlvmApi.BuildAdd(builder, holding.HoldersBase, leftItemBytes, "parq_promote_holder_addr");
        LlvmApi.BuildStore(builder, LoadMemory(state, address, 0, "parq_promote_holder"), holding.MergeHolderSlot);
        StoreMemory(state, address, 0, LlvmApi.ConstInt(state.I64, 0, 0), "parq_promote_holder_clear");
    }

    private static LlvmValueHandle EmitLoadQueueMergeHolder(LlvmCodegenState state, QueueItemHolding holding)
        => holding.Active
            ? LlvmApi.BuildLoad2(state.Target.Builder, state.I64, holding.MergeHolderSlot, "parq_merge_holder_val")
            : LlvmApi.ConstInt(state.I64, 0, 0);

    /// <summary>
    /// <c>__ashes_parallel_queue_release_held(desc)</c>: when the queue has an item dropper, waits
    /// for the root-copied word, then releases every item whose holder is this thread.
    /// </summary>
    private static void EmitParallelQueueReleaseHeldItemsFn(LlvmTargetContext target, LlvmCodegenFlavor flavor, LlvmAttributeHandle nounwindAttr)
    {
        LlvmBuilderHandle builder = target.Builder;
        LlvmValueHandle fn = AddQueueRuntimeFn(target, nounwindAttr, ParallelQueueReleaseHeldFnName, 1, returnsValue: false);
        LlvmCodegenState state = CreateBareRuntimeState(target, fn, flavor);
        LlvmTypeHandle i64 = state.I64;
        LlvmValueHandle zero = LlvmApi.ConstInt(i64, 0, 0);
        LlvmValueHandle eight = LlvmApi.ConstInt(i64, 8, 0);
        LlvmValueHandle desc = LlvmApi.GetParam(fn, 0);
        LlvmValueHandle iSlot = LlvmApi.BuildAlloca(builder, i64, "parq_held_i");
        LlvmApi.BuildStore(builder, zero, iSlot);
        LlvmValueHandle dropper = LoadMemory(state, desc, ParallelQueueItemDropper, "parq_held_dropper");
        LlvmBasicBlockHandle waitBlock = LlvmApi.AppendBasicBlockInContext(target.Context, fn, "parq_held_wait");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(target.Context, fn, "parq_held_done");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, dropper, zero, "parq_held_none"), doneBlock, waitBlock);

        LlvmApi.PositionBuilderAtEnd(builder, waitBlock);
        EmitQueueFlagWait(state, LlvmApi.BuildAdd(builder, desc, LlvmApi.ConstInt(i64, ParallelQueueRootCopied, 0), "parq_held_copied_addr"), "parq_held_copied");
        LlvmValueHandle count = LoadMemory(state, desc, ParallelQueueCount, "parq_held_n");
        LlvmValueHandle totalItems = LoadMemory(state, desc, ParallelQueueTotalItems, "parq_held_s");
        LlvmValueHandle itemsBase = LlvmApi.BuildAdd(builder,
            LlvmApi.BuildAdd(builder, desc, LlvmApi.ConstInt(i64, ParallelQueueHeaderBytes, 0), "parq_held_elems"),
            LlvmApi.BuildMul(builder, count, eight, "parq_held_nbytes"), "parq_held_items");
        LlvmValueHandle holdersBase = LlvmApi.BuildAdd(builder, itemsBase,
            LlvmApi.BuildMul(builder, totalItems, LlvmApi.ConstInt(i64, 16, 0), "parq_held_item_flag_bytes"), "parq_held_holders");
        EmitReleaseHeldItemsLoop(state, fn, iSlot, totalItems, itemsBase, holdersBase, dropper, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);
    }

    /// <summary>Releases, with <paramref name="dropper"/>, each item whose holder is this thread,
    /// then branches to <paramref name="doneBlock"/>.</summary>
    private static void EmitReleaseHeldItemsLoop(LlvmCodegenState state, LlvmValueHandle fn, LlvmValueHandle iSlot, LlvmValueHandle totalItems,
        LlvmValueHandle itemsBase, LlvmValueHandle holdersBase, LlvmValueHandle dropper, LlvmBasicBlockHandle doneBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTargetContext target = state.Target;
        LlvmTypeHandle i64 = state.I64;
        LlvmValueHandle zero = LlvmApi.ConstInt(i64, 0, 0);
        LlvmValueHandle eight = LlvmApi.ConstInt(i64, 8, 0);
        LlvmValueHandle me = EmitThreadOwnerIdentity(state);
        LlvmBasicBlockHandle loopBlock = LlvmApi.AppendBasicBlockInContext(target.Context, fn, "parq_held_loop");
        LlvmBasicBlockHandle bodyBlock = LlvmApi.AppendBasicBlockInContext(target.Context, fn, "parq_held_body");
        LlvmBasicBlockHandle dropBlock = LlvmApi.AppendBasicBlockInContext(target.Context, fn, "parq_held_drop");
        LlvmBasicBlockHandle nextBlock = LlvmApi.AppendBasicBlockInContext(target.Context, fn, "parq_held_next");
        LlvmApi.BuildBr(builder, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBlock);
        LlvmValueHandle i = LlvmApi.BuildLoad2(builder, i64, iSlot, "parq_held_i_val");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Slt, i, totalItems, "parq_held_more"), bodyBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, bodyBlock);
        LlvmValueHandle offset = LlvmApi.BuildMul(builder, i, eight, "parq_held_offset");
        LlvmValueHandle holder = LoadMemory(state, LlvmApi.BuildAdd(builder, holdersBase, offset, "parq_held_holder_addr"), 0, "parq_held_holder");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, holder, me, "parq_held_mine"), dropBlock, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, dropBlock);
        LlvmValueHandle item = LoadMemory(state, LlvmApi.BuildAdd(builder, itemsBase, offset, "parq_held_item_addr"), 0, "parq_held_item");
        LlvmTypeHandle dropperType = LlvmApi.FunctionType(i64, [i64, i64, i64]);
        LlvmApi.BuildCall2(builder, dropperType,
            LlvmApi.BuildIntToPtr(builder, dropper, LlvmApi.PointerTypeInContext(target.Context, 0), "parq_held_dropper_ptr"),
            [zero, item, zero], "parq_held_release");
        LlvmApi.BuildBr(builder, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, i, LlvmApi.ConstInt(i64, 1, 0), "parq_held_i_next"), iSlot);
        LlvmApi.BuildBr(builder, loopBlock);
    }

    /// <summary>Calls the held-item release for <paramref name="desc"/> when items may be held.</summary>
    private static void EmitReleaseHeldQueueItems(LlvmCodegenState state, LlvmValueHandle desc)
    {
        if (!QueueItemsHeldByProducer(state.Target))
        {
            return;
        }

        LlvmApi.BuildCall2(state.Target.Builder,
            LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64]),
            LlvmApi.GetNamedFunction(state.Target.Module, ParallelQueueReleaseHeldFnName), [desc], "");
    }

    /// <summary>
    /// The caller's side, at the start of the cleanup: the merge root is copied, so every waiting
    /// worker may release what it holds; then the caller releases the items it produced itself.
    /// </summary>
    private static void EmitQueueRootCopied(LlvmCodegenState state, LlvmValueHandle desc)
    {
        if (!QueueItemsHeldByProducer(state.Target))
        {
            return;
        }

        LlvmValueHandle flagAddr = LlvmApi.BuildAdd(state.Target.Builder, desc,
            LlvmApi.ConstInt(state.I64, ParallelQueueRootCopied, 0), "parq_root_copied_addr");
        EmitAtomicFetchAdd(state, flagAddr, 1, "parq_root_copied");
        EmitLinuxSyscall6(state, SyscallFutex,
            flagAddr,
            LlvmApi.ConstInt(state.I64, (ulong)FutexWakePrivate, 0),
            LlvmApi.ConstInt(state.I64, int.MaxValue, 0),
            LlvmApi.ConstInt(state.I64, 0, 0),
            LlvmApi.ConstInt(state.I64, 0, 0),
            LlvmApi.ConstInt(state.I64, 0, 0),
            "parq_root_copied_wake");
        EmitReleaseHeldQueueItems(state, desc);
    }
}
