using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

/// <summary>
/// Direct unit tests for <see cref="StateMachineTransform"/> on hand-built IR — exercising a
/// specific edges in isolation from a full async program: structured-parallelism liveness, the
/// fork/join/cleanup within-one-segment invariant, and deferred TCO reset dependencies. Without
/// these liveness cases, values needed after an <c>await</c> would be dropped from the coroutine
/// save/restore set and miscompile on resume.
/// </summary>
public sealed class StateMachineTransformTests
{
    // A minimal completed sub-task to await against. Returns the temp holding the task.
    private static void EmitCompletedTask(List<IrInst> body, int valueTemp, int taskTemp)
    {
        body.Add(new IrInst.LoadConstInt(valueTemp, 0));
        body.Add(new IrInst.CreateCompletedTask(taskTemp, valueTemp));
    }

    [Test]
    public void ParallelJoin_result_live_across_await_is_saved_and_restored()
    {
        // A `both` fork/join/cleanup group runs BEFORE the await; the joined result (temp 3,
        // defined by ParallelJoin) is then consumed AFTER the await. It must survive the suspend.
        var body = new List<IrInst>
        {
            new IrInst.LoadConstInt(1, 7),   // stand-in right-thunk closure temp
            new IrInst.ParallelFork(2, 1),   // desc = 2
            new IrInst.ParallelJoin(3, 2),   // res  = 3  (defined by ParallelJoin)
            new IrInst.ParallelCleanup(2),
        };
        EmitCompletedTask(body, valueTemp: 6, taskTemp: 5);
        body.Add(new IrInst.AwaitTask(4, 5));  // suspend/resume split
        body.Add(new IrInst.AddInt(8, 3, 4));  // uses res(3) after the await
        body.Add(new IrInst.Return(8));

        var result = StateMachineTransform.Transform(body, captureCount: 0);

        var suspend = result.Instructions.OfType<IrInst.Suspend>().ShouldHaveSingleItem();
        suspend.SaveVars.ShouldContain(v => v.SourceTemp == 3,
            "ParallelJoin result (temp 3) must be saved across the await.");
        var resume = result.Instructions.OfType<IrInst.Resume>().ShouldHaveSingleItem();
        resume.RestoreVars.ShouldContain(v => v.TargetTemp == 3,
            "ParallelJoin result (temp 3) must be restored on resume.");
    }

    [Test]
    public void ParallelFork_closure_live_across_await_is_saved_and_restored()
    {
        // The right-thunk closure (temp 1) is defined BEFORE the await and first read AFTER it by a
        // ParallelFork. GetUsedTemps must recognise ParallelFork.RightClosureTemp or temp 1 would be
        // dropped from the save set and the fork would read garbage on resume.
        var body = new List<IrInst>();
        body.Add(new IrInst.LoadConstInt(1, 7));   // closure temp, live across await
        EmitCompletedTask(body, valueTemp: 6, taskTemp: 5);
        body.Add(new IrInst.AwaitTask(4, 5));      // suspend/resume split
        body.Add(new IrInst.ParallelFork(2, 1));   // reads closure(1) after the await
        body.Add(new IrInst.ParallelJoin(3, 2));
        body.Add(new IrInst.ParallelCleanup(2));
        body.Add(new IrInst.AddInt(8, 3, 4));
        body.Add(new IrInst.Return(8));

        var result = StateMachineTransform.Transform(body, captureCount: 0);

        var suspend = result.Instructions.OfType<IrInst.Suspend>().ShouldHaveSingleItem();
        suspend.SaveVars.ShouldContain(v => v.SourceTemp == 1,
            "ParallelFork closure (temp 1) must be saved across the await.");
        var resume = result.Instructions.OfType<IrInst.Resume>().ShouldHaveSingleItem();
        resume.RestoreVars.ShouldContain(v => v.TargetTemp == 1,
            "ParallelFork closure (temp 1) must be restored on resume.");
    }

    [Test]
    public void Await_between_fork_and_cleanup_violates_invariant()
    {
        // An `await` between the fork and its cleanup would strand the worker descriptor/arena
        // across a suspend/resume — the transform must reject it rather than miscompile.
        var body = new List<IrInst>();
        body.Add(new IrInst.LoadConstInt(1, 7));
        body.Add(new IrInst.ParallelFork(2, 1));
        EmitCompletedTask(body, valueTemp: 6, taskTemp: 5);
        body.Add(new IrInst.AwaitTask(4, 5));   // illegal: between fork(2) and its cleanup
        body.Add(new IrInst.ParallelJoin(3, 2));
        body.Add(new IrInst.ParallelCleanup(2));
        body.Add(new IrInst.Return(3));

        Should.Throw<InvalidOperationException>(() => StateMachineTransform.Transform(body, captureCount: 0));
    }

    [Test]
    public void Contiguous_fork_join_cleanup_with_later_await_does_not_throw()
    {
        // The shape LowerParallelBoth actually emits: fork/join/cleanup contiguous, await afterwards.
        var body = new List<IrInst>
        {
            new IrInst.LoadConstInt(1, 7),
            new IrInst.ParallelFork(2, 1),
            new IrInst.ParallelJoin(3, 2),
            new IrInst.ParallelCleanup(2),
        };
        EmitCompletedTask(body, valueTemp: 6, taskTemp: 5);
        body.Add(new IrInst.AwaitTask(4, 5));
        body.Add(new IrInst.AddInt(8, 3, 4));
        body.Add(new IrInst.Return(8));

        Should.NotThrow(() => StateMachineTransform.Transform(body, captureCount: 0));
    }

    [Test]
    public void Lifetime_marker_temps_live_across_await_are_saved_and_restored()
    {
        var body = new List<IrInst>
        {
            new IrInst.LoadConstInt(5, 7),
            new IrInst.RcDup(6, 5),
        };
        EmitCompletedTask(body, valueTemp: 8, taskTemp: 7);
        body.Add(new IrInst.AwaitTask(9, 7));
        body.Add(new IrInst.RcDrop(6, "String"));
        body.Add(new IrInst.CleanupResource(5, "Function"));
        body.Add(new IrInst.Return(9));

        var result = StateMachineTransform.Transform(body, captureCount: 0);

        var suspend = result.Instructions.OfType<IrInst.Suspend>().ShouldHaveSingleItem();
        suspend.SaveVars.ShouldContain(variable => variable.SourceTemp == 5);
        suspend.SaveVars.ShouldContain(variable => variable.SourceTemp == 6);
        var resume = result.Instructions.OfType<IrInst.Resume>().ShouldHaveSingleItem();
        resume.RestoreVars.ShouldContain(variable => variable.TargetTemp == 5);
        resume.RestoreVars.ShouldContain(variable => variable.TargetTemp == 6);
    }

    [Test]
    public void Rc_uniqueness_source_live_across_await_is_saved_and_restored()
    {
        var body = new List<IrInst>
        {
            new IrInst.AllocAdt(5, 0, 0, RuntimeManaged: true),
        };
        EmitCompletedTask(body, valueTemp: 7, taskTemp: 6);
        body.Add(new IrInst.AwaitTask(8, 6));
        body.Add(new IrInst.RcIsUnique(9, 5));
        body.Add(new IrInst.RcDrop(5, "UnitBox", RuntimeManaged: true));
        body.Add(new IrInst.Return(9));

        StateMachineResult result = StateMachineTransform.Transform(body, captureCount: 0);

        IrInst.Suspend suspend = result.Instructions.OfType<IrInst.Suspend>().ShouldHaveSingleItem();
        suspend.SaveVars.ShouldContain(variable => variable.SourceTemp == 5);
        IrInst.Resume resume = result.Instructions.OfType<IrInst.Resume>().ShouldHaveSingleItem();
        resume.RestoreVars.ShouldContain(variable => variable.TargetTemp == 5);
    }

    [Test]
    public void Ffi_out_slots_and_native_string_pointers_live_across_await_are_saved_and_restored()
    {
        FfiType.Opaque handle = new("Handle");
        FfiType.NativeString nativeString = new(false, FfiNativeStringOwnership.Borrowed, null, null);
        var body = new List<IrInst>
        {
            new IrInst.AllocFfiOut(5, handle),
            new IrInst.LoadConstInt(6, 0),
        };
        EmitCompletedTask(body, valueTemp: 8, taskTemp: 7);
        body.Add(new IrInst.AwaitTask(9, 7));
        body.Add(new IrInst.LoadFfiOut(10, 5, handle));
        body.Add(new IrInst.CopyFfiString(11, 6, nativeString));
        body.Add(new IrInst.Return(11));

        StateMachineResult result = StateMachineTransform.Transform(body, captureCount: 0);

        IrInst.Suspend suspend = result.Instructions.OfType<IrInst.Suspend>().ShouldHaveSingleItem();
        suspend.SaveVars.ShouldContain(variable => variable.SourceTemp == 5);
        suspend.SaveVars.ShouldContain(variable => variable.SourceTemp == 6);
        IrInst.Resume resume = result.Instructions.OfType<IrInst.Resume>().ShouldHaveSingleItem();
        resume.RestoreVars.ShouldContain(variable => variable.TargetTemp == 5);
        resume.RestoreVars.ShouldContain(variable => variable.TargetTemp == 6);
    }

    [Test]
    public void Deferred_tco_reset_dependencies_live_across_await_are_saved_and_restored()
    {
        var body = new List<IrInst>
        {
            new IrInst.Label("loop"),
            new IrInst.SaveArenaState(2, 3) { CoroutineLoop = true },
            new IrInst.LoadConstInt(5, 42),
        };
        EmitCompletedTask(body, valueTemp: 7, taskTemp: 6);
        body.Add(new IrInst.AwaitTask(8, 6));
        body.Add(new IrInst.TcoResetPending(0, [5], [2, 3]));
        body.Add(new IrInst.Jump("loop"));
        body.Add(new IrInst.Return(8));

        StateMachineResult result = StateMachineTransform.Transform(body, captureCount: 0);

        IrInst.Suspend suspend = result.Instructions.OfType<IrInst.Suspend>().ShouldHaveSingleItem();
        suspend.SaveVars.ShouldContain(variable => variable.SourceTemp == 5,
            "Temps used by the resolved TCO reset must survive suspension.");
        result.Instructions.OfType<IrInst.StoreLocal>().ShouldContain(store => store.Slot == 2,
            "The loop cursor watermark must be restored on resume.");
        result.Instructions.OfType<IrInst.StoreLocal>().ShouldContain(store => store.Slot == 3,
            "The loop end watermark must be restored on resume.");
    }

    [Test]
    public void Arena_release_is_marked_only_when_an_await_separates_it_from_its_save()
    {
        var body = new List<IrInst>
        {
            new IrInst.SaveArenaState(2, 3),
        };
        EmitCompletedTask(body, valueTemp: 7, taskTemp: 6);
        body.Add(new IrInst.AwaitTask(8, 6));
        body.Add(new IrInst.SaveArenaState(5, 6));
        body.Add(new IrInst.RestoreArenaState(5, 6, 7));
        body.Add(new IrInst.ReclaimArenaChunks(6, 7));
        body.Add(new IrInst.RestoreArenaState(2, 3, 4));
        body.Add(new IrInst.ReclaimArenaChunks(3, 4));
        body.Add(new IrInst.Return(8));

        StateMachineResult result = StateMachineTransform.Transform(body, captureCount: 0);

        result.Instructions.OfType<IrInst.RestoreArenaState>().Single(restore => restore.EndLocalSlot == 3)
            .AcrossSuspend.ShouldBeTrue("The scope was entered before the await.");
        result.Instructions.OfType<IrInst.ReclaimArenaChunks>().Single(reclaim => reclaim.SavedEndSlot == 3)
            .AcrossSuspend.ShouldBeTrue("The reclaim follows its restore's decision.");
        result.Instructions.OfType<IrInst.RestoreArenaState>().Single(restore => restore.EndLocalSlot == 6)
            .AcrossSuspend.ShouldBeFalse("The scope was entered and left within one scheduler step.");
        result.Instructions.OfType<IrInst.ReclaimArenaChunks>().Single(reclaim => reclaim.SavedEndSlot == 6)
            .AcrossSuspend.ShouldBeFalse("The reclaim follows its restore's decision.");
    }
}
