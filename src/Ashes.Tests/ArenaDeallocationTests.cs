using Ashes.Frontend;
using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

public sealed class ArenaDeallocationTests
{
    // --- SaveArenaState IR structure ---

    [Test]
    public void SaveArenaState_has_cursor_and_end_slots()
    {
        var save = new IrInst.SaveArenaState(5, 6);
        save.CursorLocalSlot.ShouldBe(5);
        save.EndLocalSlot.ShouldBe(6);
    }

    [Test]
    public void RestoreArenaState_has_cursor_end_and_pre_restore_end_slots()
    {
        var restore = new IrInst.RestoreArenaState(5, 6, 7);
        restore.CursorLocalSlot.ShouldBe(5);
        restore.EndLocalSlot.ShouldBe(6);
        restore.PreRestoreEndSlot.ShouldBe(7);
    }

    [Test]
    public void ReclaimArenaChunks_has_saved_end_and_pre_restore_end_slots()
    {
        var reclaim = new IrInst.ReclaimArenaChunks(6, 7);
        reclaim.SavedEndSlot.ShouldBe(6);
        reclaim.PreRestoreEndSlot.ShouldBe(7);
    }

    // --- SaveArenaState emitted at ownership scope entry ---

    [Test]
    public void Let_scope_emits_SaveArenaState()
    {
        var ir = LowerProgram("let x = 42 in x + 1");
        HasSaveArenaState(ir.EntryFunction.Instructions).ShouldBeTrue(
            "Let expression should emit SaveArenaState at scope entry.");
    }

    [Test]
    public void Match_arm_emits_SaveArenaState()
    {
        var ir = LowerProgram(
            """
            match 1 with
                | 1 -> 42
                | _ -> 0
            """);
        HasSaveArenaState(ir.EntryFunction.Instructions).ShouldBeTrue(
            "Match arm should emit SaveArenaState at scope entry.");
    }

    // --- RestoreArenaState emitted for copy-type results ---

    [Test]
    public void Int_body_let_emits_RestoreArenaState()
    {
        var ir = LowerProgram("let x = 42 in x + 1");
        HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeTrue(
            "Let expression with Int body should emit RestoreArenaState.");
    }

    [Test]
    public void Bool_body_let_emits_RestoreArenaState()
    {
        var ir = LowerProgram("let x = 42 in x >= 0");
        HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeTrue(
            "Let expression with Bool body should emit RestoreArenaState.");
    }

    [Test]
    public void Float_body_let_emits_RestoreArenaState()
    {
        var ir = LowerProgram("let x = 3.14 in x + 1.0");
        HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeTrue(
            "Let expression with Float body should emit RestoreArenaState.");
    }

    [Test]
    public void Match_with_int_result_emits_RestoreArenaState()
    {
        var ir = LowerProgram(
            """
            match 1 with
                | 1 -> 42
                | _ -> 0
            """);
        var insts = ir.EntryFunction.Instructions;
        var restoreCount = insts.Count(i => i is IrInst.RestoreArenaState);
        var saveCount = insts.Count(i => i is IrInst.SaveArenaState);

        // Each arm has RestoreArenaState on cleanup path AND on success path
        // (because Int is a copy type). So restoreCount > saveCount.
        restoreCount.ShouldBeGreaterThan(saveCount,
            "Int-result match should emit RestoreArenaState on both cleanup and success paths.");
    }

    // --- RestoreArenaState for heap-type results depends on result provenance ---

    [Test]
    public void String_body_let_does_not_emit_RestoreArenaState()
    {
        var ir = LowerProgram("let x = 42 in \"hello\"");
        HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeFalse(
            "Let expression with String body should NOT emit RestoreArenaState.");
    }

    [Test]
    public void Runtime_managed_list_body_let_emits_RestoreArenaState()
    {
        var ir = LowerProgram("let x = 42 in [1, 2, 3]");
        HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeTrue(
            "An independent runtime-managed list result permits the let arena to reset.");
    }

    [Test]
    public void Match_with_string_result_does_not_emit_RestoreArenaState_on_success_path()
    {
        // With arm cleanup paths, each match arm emits RestoreArenaState on the
        // failure (cleanup) path. For heap-type results (String), the success path
        // does NOT emit RestoreArenaState. So the total RestoreArenaState count
        // equals the number of arms (cleanup only, not success).
        var ir = LowerProgram(
            """
            match 1 with
                | 1 -> "yes"
                | _ -> "no"
            """);
        var insts = ir.EntryFunction.Instructions;
        var restoreCount = insts.Count(i => i is IrInst.RestoreArenaState);
        var saveCount = insts.Count(i => i is IrInst.SaveArenaState);

        // Each arm has one SaveArenaState and one RestoreArenaState (cleanup only).
        // Success path does NOT restore because String is a heap type.
        restoreCount.ShouldBe(saveCount,
            "String-result match should only emit RestoreArenaState on cleanup paths, " +
            "not on success paths.");
    }

    // --- Save/Restore slot pairing ---

    [Test]
    public void Save_and_Restore_use_matching_slots()
    {
        var ir = LowerProgram("let x = 42 in x + 1");
        var insts = ir.EntryFunction.Instructions;

        var save = insts.OfType<IrInst.SaveArenaState>().First();
        var restore = insts.OfType<IrInst.RestoreArenaState>().First();

        save.CursorLocalSlot.ShouldBe(restore.CursorLocalSlot,
            "SaveArenaState and RestoreArenaState should use the same cursor slot.");
        save.EndLocalSlot.ShouldBe(restore.EndLocalSlot,
            "SaveArenaState and RestoreArenaState should use the same end slot.");
    }

    // --- Nested scopes: multiple saves ---

    [Test]
    public void Nested_let_emits_multiple_SaveArenaState()
    {
        var ir = LowerProgram(
            """
            let x = 1 in
            let y = 2 in
            x + y
            """);
        var saveCount = ir.EntryFunction.Instructions.Count(i => i is IrInst.SaveArenaState);
        saveCount.ShouldBeGreaterThanOrEqualTo(2,
            "Nested let expressions should emit SaveArenaState for each scope.");
    }

    [Test]
    public void Nested_let_with_int_result_emits_multiple_RestoreArenaState()
    {
        var ir = LowerProgram(
            """
            let x = 1 in
            let y = 2 in
            x + y
            """);
        var restoreCount = ir.EntryFunction.Instructions.Count(i => i is IrInst.RestoreArenaState);
        restoreCount.ShouldBeGreaterThanOrEqualTo(2,
            "Nested let expressions with Int result should emit RestoreArenaState for each scope.");
    }

    // --- Lambda functions get arena save/restore ---

    [Test]
    public void Lambda_with_let_and_int_body_emits_SaveArenaState()
    {
        var ir = LowerProgram("let f = given (x) -> let y = x + 1 in y + 2 in Ashes.IO.print(f(42))");
        // The lambda function should have SaveArenaState from the inner let scope
        var lambdaFunc = ir.Functions.First();
        HasSaveArenaState(lambdaFunc.Instructions).ShouldBeTrue(
            "Lambda function with let binding should emit SaveArenaState.");
    }

    // --- Owned value with copy-type body still gets arena reset ---

    [Test]
    public void Owned_string_with_int_body_emits_both_Drop_and_RestoreArenaState()
    {
        var ir = LowerProgram(
            """
            let s = "hello" in
            42
            """);
        var insts = ir.EntryFunction.Instructions;
        HasDropInstruction(insts, "String").ShouldBeTrue(
            "String binding should still get Drop instruction.");
        HasRestoreArenaState(insts).ShouldBeTrue(
            "Int result body should emit RestoreArenaState after drops.");
    }

    // --- Watermark placement: SaveArenaState before heap-allocating let-bound value ---

    [Test]
    public void SaveArenaState_emitted_before_list_alloc_in_let()
    {
        // When the let-bound value allocates on the heap (list construction),
        // SaveArenaState must appear BEFORE the Alloc instructions so that
        // the arena watermark covers those allocations.
        var ir = LowerProgram("let xs = [1, 2, 3] in 0");
        var insts = ir.EntryFunction.Instructions;

        var saveIndex = insts.FindIndex(i => i is IrInst.SaveArenaState);
        var firstAllocIndex = insts.FindIndex(i => i is IrInst.Alloc);

        saveIndex.ShouldBeGreaterThanOrEqualTo(0, "Should emit SaveArenaState.");
        firstAllocIndex.ShouldBeGreaterThanOrEqualTo(0, "Should emit Alloc for list construction.");
        saveIndex.ShouldBeLessThan(firstAllocIndex,
            "SaveArenaState must precede heap allocations from the let-bound value.");
    }

    [Test]
    public void Heap_let_value_with_copy_body_emits_RestoreArenaState()
    {
        // let xs = [1, 2, 3] in 0 — the body is Int (copy type),
        // so RestoreArenaState should be emitted to reclaim the list allocation.
        var ir = LowerProgram("let xs = [1, 2, 3] in 0");
        HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeTrue(
            "Copy-type body after heap-allocating let value should emit RestoreArenaState.");
    }

    [Test]
    public void SaveArenaState_emitted_before_tuple_alloc_in_let()
    {
        var ir = LowerProgram("let t = (1, 2) in 0");
        var insts = ir.EntryFunction.Instructions;

        var saveIndex = insts.FindIndex(i => i is IrInst.SaveArenaState);
        var firstAllocIndex = insts.FindIndex(i => i is IrInst.Alloc);

        saveIndex.ShouldBeGreaterThanOrEqualTo(0, "Should emit SaveArenaState.");
        firstAllocIndex.ShouldBeGreaterThanOrEqualTo(0, "Should emit Alloc for tuple construction.");
        saveIndex.ShouldBeLessThan(firstAllocIndex,
            "SaveArenaState must precede heap allocations from the let-bound tuple.");
    }

    // --- Match arm failure cleanup: RestoreArenaState on failed paths ---

    [Test]
    public void Failed_match_arm_emits_RestoreArenaState_on_cleanup_path()
    {
        // When a match arm's pattern fails, the cleanup path should:
        // 1. Label (match_arm_cleanup) — the pattern/guard failure target
        // 2. RestoreArenaState — reclaim allocations from the failed arm
        // 3. Jump — proceed to the next arm or noMatch
        var ir = LowerProgram(
            """
            match 1 with
                | 0 -> 42
                | _ -> 0
            """);
        var insts = ir.EntryFunction.Instructions;

        // Find a cleanup path: Label followed by RestoreArenaState + ReclaimArenaChunks followed by Jump
        bool foundCleanupPath = false;
        for (int i = 0; i < insts.Count - 3; i++)
        {
            if (insts[i] is IrInst.Label
                && insts[i + 1] is IrInst.RestoreArenaState
                && insts[i + 2] is IrInst.ReclaimArenaChunks
                && insts[i + 3] is IrInst.Jump)
            {
                foundCleanupPath = true;
                break;
            }
        }
        foundCleanupPath.ShouldBeTrue(
            "Match arm should have a cleanup path: Label → RestoreArenaState → ReclaimArenaChunks → Jump.");
    }

    [Test]
    public void Guard_failure_with_heap_allocating_guard_emits_cleanup_for_guard_allocations()
    {
        var ir = LowerProgram(
            """
            match 42 with
                | n when (let xs = [n, n + 1, n + 2] in false) -> 1
                | _ -> 0
            """);
        var instructions = ir.EntryFunction.Instructions;

        var jumpIfFalseIndex = instructions.FindIndex(i => i is IrInst.JumpIfFalse);
        jumpIfFalseIndex.ShouldBeGreaterThanOrEqualTo(0, "Guarded arm should branch to a cleanup label when the guard is false.");

        instructions.Take(jumpIfFalseIndex).Any(i => i is IrInst.Alloc).ShouldBeTrue(
            "The guard should allocate heap-backed list cells before evaluating the false guard branch.");

        var jumpIfFalse = (IrInst.JumpIfFalse)instructions[jumpIfFalseIndex];
        var cleanupLabelIndex = instructions.FindIndex(i => i is IrInst.Label label && string.Equals(label.Name, jumpIfFalse.Target, StringComparison.Ordinal));
        cleanupLabelIndex.ShouldBeGreaterThan(jumpIfFalseIndex,
            "Guard cleanup label should appear after the guard branch.");

        cleanupLabelIndex.ShouldBeLessThan(instructions.Count - 3,
            "Guard cleanup label should be followed by RestoreArenaState, ReclaimArenaChunks, and Jump.");
        instructions[cleanupLabelIndex + 1].ShouldBeOfType<IrInst.RestoreArenaState>(
            "Guard cleanup should restore the arena watermark before continuing to the next arm.");
        instructions[cleanupLabelIndex + 2].ShouldBeOfType<IrInst.ReclaimArenaChunks>(
            "Guard cleanup should reclaim abandoned arena chunks after restoring the watermark.");
        instructions[cleanupLabelIndex + 3].ShouldBeOfType<IrInst.Jump>(
            "Guard cleanup should jump to the next arm after reclaiming allocations.");

        var restore = (IrInst.RestoreArenaState)instructions[cleanupLabelIndex + 1];
        var reclaim = (IrInst.ReclaimArenaChunks)instructions[cleanupLabelIndex + 2];
        instructions.Take(cleanupLabelIndex)
            .OfType<IrInst.SaveArenaState>()
            .Any(save => save.CursorLocalSlot == restore.CursorLocalSlot
                      && save.EndLocalSlot == restore.EndLocalSlot)
            .ShouldBeTrue("Guard cleanup should restore one of the arena watermarks saved before the guarded arm.");
        reclaim.SavedEndSlot.ShouldBe(restore.EndLocalSlot,
            "Guard cleanup should reclaim using the same saved end slot that RestoreArenaState restores.");
        reclaim.PreRestoreEndSlot.ShouldBe(restore.PreRestoreEndSlot,
            "Guard cleanup should reclaim using the end pointer captured by RestoreArenaState.");
    }

    [Test]
    public void Match_arm_cleanup_RestoreArenaState_uses_same_slots_as_Save()
    {
        var ir = LowerProgram(
            """
            match 1 with
                | 0 -> 42
                | _ -> 0
            """);
        var insts = ir.EntryFunction.Instructions;

        // Each SaveArenaState should have a corresponding RestoreArenaState on
        // the cleanup path using the same slot pair.
        var saves = insts.OfType<IrInst.SaveArenaState>().ToList();
        saves.Count.ShouldBeGreaterThanOrEqualTo(1);

        foreach (var save in saves)
        {
            var matchingRestores = insts.OfType<IrInst.RestoreArenaState>()
                .Where(r => r.CursorLocalSlot == save.CursorLocalSlot
                         && r.EndLocalSlot == save.EndLocalSlot)
                .ToList();
            matchingRestores.Count.ShouldBeGreaterThanOrEqualTo(1,
                $"SaveArenaState(cursor={save.CursorLocalSlot}, end={save.EndLocalSlot}) " +
                "should have at least one matching RestoreArenaState (cleanup or success path).");
        }
    }

    // --- TCO loop iteration arena reset ---

    [Test]
    public void TCO_loop_with_int_args_emits_SaveArenaState_after_body_label()
    {
        var ir = LowerProgram(
            """
            let recursive sum = given (n) -> given (acc) ->
                if n == 0 then acc
                else sum (n - 1) (acc + n)
            in sum 100 0
            """);
        var tcoFunc = FindTcoFunction(ir);
        var insts = tcoFunc.Instructions;

        // Find the body label (contains "_body")
        var bodyLabelIdx = insts.FindIndex(i => i is IrInst.Label lbl && lbl.Name.Contains("_body", StringComparison.Ordinal));
        bodyLabelIdx.ShouldBeGreaterThanOrEqualTo(0, "TCO function should have a body label.");

        // SaveArenaState should appear right after the body label
        var nextInst = insts[bodyLabelIdx + 1];
        nextInst.ShouldBeOfType<IrInst.SaveArenaState>(
            "SaveArenaState should be emitted immediately after the TCO body label.");
    }

    [Test]
    public void TCO_loop_with_int_args_emits_RestoreArenaState_before_jump_back()
    {
        var ir = LowerProgram(
            """
            let recursive sum = given (n) -> given (acc) ->
                if n == 0 then acc
                else sum (n - 1) (acc + n)
            in sum 100 0
            """);
        var tcoFunc = FindTcoFunction(ir);
        var insts = tcoFunc.Instructions;

        // Find the tail-call jump back: RestoreArenaState + ReclaimArenaChunks followed by Jump to body label
        bool foundTcoRestore = false;
        for (int i = 0; i < insts.Count - 3; i++)
        {
            if (insts[i] is IrInst.RestoreArenaState
                && insts[i + 1] is IrInst.ReclaimArenaChunks
                && insts[i + 2] is IrInst.RestoreStackPointer
                && insts[i + 3] is IrInst.Jump j
                && j.Target.Contains("_body", StringComparison.Ordinal))
            {
                foundTcoRestore = true;
                break;
            }
        }
        foundTcoRestore.ShouldBeTrue(
            "TCO loop with copy-type args should emit RestoreArenaState + ReclaimArenaChunks + RestoreStackPointer before jumping back.");
    }

    [Test]
    public void TCO_loop_with_int_args_save_restore_slots_match()
    {
        var ir = LowerProgram(
            """
            let recursive sum = given (n) -> given (acc) ->
                if n == 0 then acc
                else sum (n - 1) (acc + n)
            in sum 100 0
            """);
        var tcoFunc = FindTcoFunction(ir);
        var insts = tcoFunc.Instructions;

        // Find the SaveArenaState after body label
        var bodyLabelIdx = insts.FindIndex(i => i is IrInst.Label lbl && lbl.Name.Contains("_body", StringComparison.Ordinal));
        var save = (IrInst.SaveArenaState)insts[bodyLabelIdx + 1];

        // Find RestoreArenaState + ReclaimArenaChunks before the jump back
        for (int i = 0; i < insts.Count - 3; i++)
        {
            if (insts[i] is IrInst.RestoreArenaState restore
                && insts[i + 1] is IrInst.ReclaimArenaChunks
                && insts[i + 2] is IrInst.RestoreStackPointer
                && insts[i + 3] is IrInst.Jump j
                && j.Target.Contains("_body", StringComparison.Ordinal))
            {
                restore.CursorLocalSlot.ShouldBe(save.CursorLocalSlot,
                    "TCO arena Save and Restore should use matching cursor slots.");
                restore.EndLocalSlot.ShouldBe(save.EndLocalSlot,
                    "TCO arena Save and Restore should use matching end slots.");
                return;
            }
        }
        Assert.Fail("Expected RestoreArenaState before TCO jump-back.");
    }

    [Test]
    public void TCO_loop_with_inferred_list_of_int_arg_uses_runtime_ownership()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive build = given (n) -> given (acc) ->
                if n == 0 then acc
                else build (n - 1) (n :: acc)
            in build 5 []
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.Alloc
        {
            RuntimeManaged: true,
        }).ShouldBeTrue();
        instructions.Any(instruction => instruction is
            IrInst.CopyOutArena { RuntimeManaged: false, Purpose: not IrInst.CopyOutPurpose.ArenaResultBoundary }
            or IrInst.CopyOutList { RuntimeManaged: false, Purpose: not IrInst.CopyOutPurpose.ArenaResultBoundary }).ShouldBeFalse();
        instructions.Any(instruction => instruction is IrInst.ReclaimArenaChunks).ShouldBeTrue();
    }

    [Test]
    public void TCO_loop_with_list_arg_still_emits_SaveArenaState_after_body_label()
    {
        // SaveArenaState is always emitted at loop body start for the per-iteration watermark.
        var ir = LowerProgram(
            """
            let recursive build = given (n) -> given (acc) ->
                if n == 0 then acc
                else build (n - 1) (n :: acc)
            in build 5 []
            """);
        var tcoFunc = FindTcoFunction(ir);
        var insts = tcoFunc.Instructions;

        var bodyLabelIdx = insts.FindIndex(i => i is IrInst.Label lbl && lbl.Name.Contains("_body", StringComparison.Ordinal));
        bodyLabelIdx.ShouldBeGreaterThanOrEqualTo(0, "TCO function should have a body label.");
        insts[bodyLabelIdx + 1].ShouldBeOfType<IrInst.SaveArenaState>(
            "SaveArenaState should be emitted immediately after the TCO body label.");
    }

    [Test]
    public void Runtime_managed_TCO_parameter_exit_drop_stays_inside_its_active_guard()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive build = given (n) -> given (text) ->
                if n == 0 then text
                else build(n - 1)(text + "x")
            in build(5)("")
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.OfType<IrInst.RcDrop>()
            .Where(drop => string.Equals(drop.TypeName, "String", StringComparison.Ordinal)
                && drop.RuntimeManaged)
            .All(drop => drop.OwnerSlot == -1)
            .ShouldBeTrue(
                "TCO replacement and conditional exit drops are manually placed; lifetime placement " +
                "must not move an exit drop out of its active/returned-value guard.");
    }

    [Test]
    public void Runtime_managed_TCO_normalizes_all_successor_arguments_before_dropping_predecessors()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive build : Int -> BigInt -> BigInt -> BigInt =
                given n -> given left -> given right ->
                    if n == 0 then left
                    else build(n - 1)(right)(left * right)
            in build(5)(1N)(2N)
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;
        int firstReplacementDrop = instructions.FindIndex(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "BigInt",
            OwnerSlot: -1,
            RuntimeManaged: true,
        });
        int backEdgeRestore = instructions.FindIndex(
            firstReplacementDrop,
            instruction => instruction is IrInst.RestoreArenaState);

        firstReplacementDrop.ShouldBeGreaterThanOrEqualTo(0);
        backEdgeRestore.ShouldBeGreaterThan(firstReplacementDrop);
        instructions.Skip(firstReplacementDrop).Take(backEdgeRestore - firstReplacementDrop)
            .Any(instruction => instruction is IrInst.CopyOutArena
            {
                StaticSizeBytes: IrInst.CopyOutArena.BigIntSize,
                RuntimeManaged: true,
                Purpose: IrInst.CopyOutPurpose.RcNormalization,
            })
            .ShouldBeFalse(
                "Parallel TCO assignment may alias predecessor parameters; every successor must own " +
                "its normalized value before any predecessor can be released and reused.");
        instructions.Any(instruction => instruction is IrInst.RcDup
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "A direct successor reference to another RC parameter needs its own ownership before " +
            "the predecessor parameter set is released.");
    }

    [Test]
    public void Runtime_managed_TCO_result_is_retained_for_the_next_normalized_call()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive prepend = given (n) -> given (acc) ->
                if n == 0 then acc
                else prepend(n - 1)("x" :: acc)
            in
                let recursive lines = given (n) -> given (acc) ->
                    if n == 0 then acc
                    else lines(n - 1)(prepend(60)(acc))
                in lines(5)([])
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("lines");

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        summary.TcoParamFacts[1].ArenaSelfContainedListRebuild.ShouldBeTrue(
            "A helper result can rebuild an arena-self-contained list while retaining an input tail.");
        IrFunction linesTcoFunction = ir.Functions.Single(function =>
            string.Equals(function.Origin?.Source?.SourceName, "lines", StringComparison.Ordinal)
            && function.Instructions.Any(instruction => instruction is IrInst.Jump jump
                && jump.Target.Contains("_body", StringComparison.Ordinal)));
        linesTcoFunction.Instructions.Any(instruction => instruction is IrInst.CallClosure
        {
            RuntimeManagedArgumentFlagTemp: >= 0,
        } or IrInst.CallKnown
        {
            RuntimeManagedArgumentFlagTemp: >= 0,
        }).ShouldBeTrue(
            "An already RC-owned accumulator must be retained for a normalizing parameter " +
            "instead of being cloned again at every outer-loop call.");
        linesTcoFunction.Instructions.Any(instruction => instruction is IrInst.LoadArgumentOwnership)
            .ShouldBeTrue(
                "The normalized function entry must select between adopting a transferred RC " +
                "argument and copying an unknown arena argument.");
    }

    [Test]
    public void TCO_same_named_non_self_call_does_not_disqualify_exact_fresh_list_rebuild()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build remaining values replacement =
                if remaining <= 0
                then values
                else if remaining == 1
                then build(remaining - 1)(["x"])(replacement)
                else
                    let build a b c = b
                    in build(remaining - 1)(replacement)(replacement)
            in build(2)([])([])
            """);
        FunctionOwnershipSummary summary = lowering.GetOwnershipSummaries("build")
            .Single(candidate => candidate.TcoParamFacts.Any(fact =>
                fact.ArenaSelfContainedListRebuild));
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.TcoParamFacts[1].ArenaSelfContainedListRebuild.ShouldBeTrue();
        instructions.Count(instruction => instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal)).ShouldBe(1,
            "Only the exact recursive call participates in TCO and the whole-loop rebuild fact.");
        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The exact fresh-list edge should enable runtime list ownership despite an ordinary same-named call.");
    }

    [Test]
    public void TCO_duplicate_parameter_names_apply_fresh_list_rebuild_to_the_visible_binding_slot()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build value value remaining =
                if remaining <= 0
                then value
                else build(value)(["x"])(remaining - 1)
            in build([])([])(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].ArenaSelfContainedListRebuild.ShouldBeFalse();
        summary.TcoParamFacts[1].ArenaSelfContainedListRebuild.ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The positional fresh-list fact must attach to the visible binding's distinct slot.");
    }

    [Test]
    public void TCO_duplicate_parameter_fact_for_a_shadowed_binding_does_not_attach_to_the_visible_slot()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build value value remaining =
                if remaining <= 0
                then value
                else build(["x"])(value)(remaining - 1)
            in build([])([])(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].ArenaSelfContainedListRebuild.ShouldBeTrue();
        summary.TcoParamFacts[1].ArenaSelfContainedListRebuild.ShouldBeFalse();
        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
        }).ShouldBeFalse(
            "A shadowed binding's positional fact must not be rejoined to the visible same-named binding.");
        HasTcoBackEdgeReclaim(instructions).ShouldBeTrue(
            "The visible binding's unchanged-passthrough fact must still license the reset.");
    }

    [Test]
    public void TCO_mixed_fresh_and_shared_list_edges_do_not_enable_whole_loop_rebuild_ownership()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build values remaining =
                if remaining <= 0
                then values
                else if remaining == 1
                then build(["fresh"])(remaining - 1)
                else build("shared" :: values)(remaining - 1)
            in build([])(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].ArenaSelfContainedListRebuild.ShouldBeFalse(
            "One shared-spine edge must make the whole-loop rebuild fact fail closed.");
        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.GrownCons,
            "A fresh one-cell start beside edges that grow the list leaves it a grown accumulator.");
        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The grown accumulator lives on the reference-counted heap, where the fresh edge releases the previous spine.");
    }

    [Test]
    public void TCO_loop_with_list_of_list_arg_uses_runtime_ownership()
    {
        // TList(TList(Int)): each iteration creates a new inner list [n] and prepends it
        // to acc. The inner list has copy-type elements, so the outer cell + inner chain
        // can be normalized as one runtime-owned outer and inner graph.
        IrProgram ir = LowerProgram(
            """
            let recursive build = given (n) -> given (acc) ->
                if n == 0 then acc
                else build (n - 1) ([n] :: acc)
            in build 5 []
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            HeadCopy: IrInst.ListHeadCopyKind.InnerList,
            RuntimeManaged: true,
        }).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell).ShouldBeFalse();
        instructions.Any(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "List",
            RuntimeManaged: true,
        }).ShouldBeTrue();
    }

    [Test]
    public void TCO_single_param_with_int_arg_emits_RestoreArenaState()
    {
        // Single-parameter TCO: let recursive countdown = given n -> if n == 0 then 0 else countdown (n - 1)
        var ir = LowerProgram(
            """
            let recursive countdown = given (n) ->
                if n == 0 then 0
                else countdown (n - 1)
            in countdown 100
            """);
        var tcoFunc = FindTcoFunction(ir);
        var insts = tcoFunc.Instructions;

        bool foundTcoRestore = false;
        for (int i = 0; i < insts.Count - 3; i++)
        {
            if (insts[i] is IrInst.RestoreArenaState
                && insts[i + 1] is IrInst.ReclaimArenaChunks
                && insts[i + 2] is IrInst.RestoreStackPointer
                && insts[i + 3] is IrInst.Jump j
                && j.Target.Contains("_body", StringComparison.Ordinal))
            {
                foundTcoRestore = true;
                break;
            }
        }
        foundTcoRestore.ShouldBeTrue(
            "Single-param TCO loop with Int arg should emit RestoreArenaState + ReclaimArenaChunks + RestoreStackPointer before jump-back.");
    }

    [Test]
    public void TCO_loop_invariant_summary_fact_licenses_the_live_back_edge_reset()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build : List(Str) -> Int -> Str -> Str = given table -> given remaining -> given acc ->
                if remaining <= 0
                then acc
                else
                    match table with
                        | [] -> acc
                        | head :: _ -> build(table)(remaining - 1)(acc + head)
            in build(["x"])(5)("")
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.UnchangedPassthrough);
        HasTcoBackEdgeReclaim(instructions).ShouldBeTrue(
            "The canonical unchanged-passthrough fact should keep the invariant list below the loop watermark.");
    }

    [Test]
    public void TCO_shadowed_heap_parameter_is_copied_to_the_rc_heap_before_the_back_edge_reset()
    {
        // The rebound list is a fresh start beside the handed-on parameter, so the parameter is a
        // choice accumulator on the reference-counted heap: the back edge copies the arena list
        // `["next"]` there before its reset reclaims the iteration, and the reset is safe.
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build : List(Str) -> Int -> Str -> Str = given table -> given remaining -> given acc ->
                if remaining <= 0
                then acc
                else if remaining == 1
                then build(table)(remaining - 1)(acc + "x")
                else
                    let table = ["next"]
                    in build(table)(remaining - 1)(acc + "x")
            in build(["seed"])(5)("")
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        summary.TcoParamFacts[0].ChoiceAccumulatorRebuild.ShouldBeTrue();
        HasTcoBackEdgeReclaim(instructions).ShouldBeTrue();
        int backEdgeIndex = instructions.FindLastIndex(instruction => instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal));
        int reclaimIndex = instructions.FindLastIndex(backEdgeIndex, instruction => instruction is IrInst.ReclaimArenaChunks);
        int armIndex = instructions.FindLastIndex(reclaimIndex, instruction => instruction is IrInst.Label label
            && label.Name.StartsWith("else", StringComparison.Ordinal));
        instructions.Skip(armIndex).Take(reclaimIndex - armIndex).Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
            Purpose: IrInst.CopyOutPurpose.RcNormalization,
        }).ShouldBeTrue("The rebound list reaches the reference-counted heap before the reset reclaims the iteration.");
    }

    // --- Extended TCO copy-out ---

    [Test]
    public void TCO_loop_with_list_of_string_arg_uses_runtime_ownership()
    {
        // TList(TStr): each iteration creates a string and prepends it to acc.
        // The cons cell and String head form one runtime-owned graph.
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build = given (n) -> given (acc) ->
                if n == 0 then acc
                else build (n - 1) ("x" :: acc)
            in build 5 []
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.GrownCons);
        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            HeadCopy: IrInst.ListHeadCopyKind.String,
            RuntimeManaged: true,
        }).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell).ShouldBeFalse();
        instructions.Any(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "String",
            RuntimeManaged: true,
        }).ShouldBeTrue();
    }

    [Test]
    public void TCO_shadowed_cons_tail_does_not_enable_runtime_list_ownership()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build n acc replacement =
                if n <= 0
                then acc
                else
                    let acc = replacement
                    in build(n - 1)("x" :: acc)(replacement)
            in build(5)([])([])
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        instructions.Any(instruction => instruction is IrInst.Alloc
        {
            RuntimeManaged: true,
        }).ShouldBeFalse(
            "A cons ending in a same-named rebound local must not make the original parameter RC-owned.");
        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
        }).ShouldBeFalse();
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell).ShouldBeFalse(
            "A shallow top-cell copy would leave the fresh rebound tail above the reclaimed watermark.");
        HasTcoBackEdgeReclaim(instructions).ShouldBeFalse();
    }

    [Test]
    public void TCO_duplicate_parameter_names_apply_grown_cons_to_the_visible_binding_slot()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build value value remaining =
                if remaining <= 0
                then value
                else build(value)("x" :: value)(remaining - 1)
            in build([])([])(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.GrownCons);
        instructions.Any(instruction => instruction is IrInst.Alloc
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The positional grown-cons fact must attach to the visible binding's distinct slot.");
    }

    [Test]
    public void TCO_shadowed_self_name_call_remains_an_ordinary_call()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build n acc replacement =
                if n <= 0
                then acc
                else if n == 1
                then build(n - 1)("x" :: acc)(replacement)
                else
                    let build a b c = b
                    in build(n - 1)(replacement)(replacement)
            in build(3)([])([])
            """);
        FunctionOwnershipSummary summary = lowering.GetOwnershipSummaries("build")
            .Single(candidate => candidate.TcoParamFacts.Any(fact =>
                fact.Shape == TcoSelfCallArgumentShape.GrownCons));
        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.GrownCons);

        List<IrInst> instructions = FindTcoFunction(ir).Instructions;
        int backEdgeCount = instructions.Count(instruction => instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal));
        backEdgeCount.ShouldBe(1,
            "Only the exact recursive self-call may become a TCO back edge; a same-named local function call must remain ordinary.");
    }

    [Test]
    public void TCO_loop_returning_its_string_parameter_hands_the_reference_over()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive pick : Int -> Str -> Str = given n -> given text ->
                match n with
                    | 0 -> "done"
                    | _ -> if n < 0 then text else pick (n - 1) text
            in pick 3 ("a" + "b")
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;
        int joinIndex = instructions.FindIndex(instruction => instruction is IrInst.Label label
            && label.Name.StartsWith("endif_", StringComparison.Ordinal));
        bool parameterArmOwnsItsReference = joinIndex >= 0
            && instructions.Skip(joinIndex).TakeWhile(instruction => instruction is not IrInst.Label { Name: var name }
                || !name.StartsWith("match_end_", StringComparison.Ordinal)).Any(instruction => instruction is IrInst.RcDup);

        (parameterArmOwnsItsReference || instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_tco_exit_transfer_not_selected", StringComparison.Ordinal))).ShouldBeTrue(
                "A loop whose arm returns the parameter itself must not release the string it returns: either the "
                + "exit hands the parameter's reference over, or the join gives the parameter arm a reference of its "
                + "own beside the owned literal arm.");
    }

    [Test]
    public void TCO_loop_with_tuple_head_list_accumulator_uses_runtime_ownership()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive build : Int -> List((Int, Str)) -> List((Int, Str)) = given n -> given acc ->
                if n == 0 then acc
                else build (n - 1) ((n, "x") :: acc)
            in build 5 []
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_normalize_list", StringComparison.Ordinal)).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.Alloc
        {
            SizeBytes: 16,
            RuntimeManaged: true,
        }).ShouldBeTrue("The tuple head itself must be allocated under RC before the list owns it.");
        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_tco_exit_transfer_not_selected", StringComparison.Ordinal)).ShouldBeTrue(
                "The final accumulator must bypass its conditional exit-drop path when it transfers to the caller.");
        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_list_overwrite", StringComparison.Ordinal)).ShouldBeFalse(
                "A growing list with pointer-bearing record heads must retain the recursive RC path.");
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell
            or IrInst.CopyOutList { RuntimeManaged: false }).ShouldBeFalse();
    }

    [Test]
    public void TCO_loop_with_record_head_list_accumulator_uses_runtime_ownership()
    {
        IrProgram ir = LowerProgram(
            """
            type Item =
                | text: Str
                | value: Int

            let recursive build : Int -> List(Item) -> List(Item) = given n -> given acc ->
                if n == 0 then acc
                else build (n - 1) (Item(text = "x", value = n) :: acc)
            in build 5 []
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_normalize_list", StringComparison.Ordinal)).ShouldBeTrue();
        // A list of records the ownership contract covers is returned owned: the exit retains the
        // final accumulator for the caller, and the loop's exit then releases its own reference.
        int exitRetain = instructions.FindIndex(instruction => instruction is IrInst.Label label
            && label.Name.StartsWith("endif", StringComparison.Ordinal));
        exitRetain.ShouldBeGreaterThan(0);
        instructions.Skip(exitRetain).Any(instruction => instruction is IrInst.RcDup { RuntimeManaged: true }).ShouldBeTrue(
            "The returned accumulator holds a reference of its own.");
        ReleaseIr.Releases(ir, instructions.Skip(exitRetain), "List").ShouldBeTrue(
            "The loop's exit releases its reference to the accumulator.");
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell
            or IrInst.CopyOutList { RuntimeManaged: false }).ShouldBeFalse();
    }

    [Test]
    public void TCO_loop_with_consumed_list_tail_keeps_one_runtime_regime()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive reverse : List(Str) -> List(Str) -> List(Str) = given acc -> given rest ->
                match rest with
                    | [] -> acc
                    | head :: tail -> reverse (head :: acc) tail
            in reverse [] ["a", "b"]
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("reverse");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.GrownCons);
        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.ConsumedTail);
        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The consumed tail fact should admit both list parameters to one RC reset regime.");
        instructions.Any(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "List",
            RuntimeManaged: true,
        }).ShouldBeTrue();
        lowering.PatternBindingOwnershipDecisions.ShouldContain(decision =>
            string.Equals(decision.BindingName, "tail", StringComparison.Ordinal)
            && decision.PlacementOutcome == PatternBindingPlacementOutcome.TransferredToSameParameter);
        lowering.CountProtectivePatternBindingOwners().ShouldBe(1,
            "Only the head embedded into the rebuilt accumulator needs a binding owner.");
        instructions.Any(instruction => instruction is IrInst.RcDup { MayBeEmpty: true }).ShouldBeTrue(
            "A nil same-parameter transfer must bypass RC header access.");
        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_tco_alias_duplicated", StringComparison.Ordinal)).ShouldBeFalse(
                "The source-name TCO alias path must remain deleted.");
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell
            or IrInst.CopyOutList { RuntimeManaged: false, Purpose: not IrInst.CopyOutPurpose.ArenaResultBoundary }).ShouldBeFalse();
    }

    [Test]
    public void TCO_let_shadowed_consumed_tail_does_not_enable_runtime_list_ownership()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive consume values replacement remaining =
                if remaining <= 0
                then replacement
                else
                    match values with
                        | [] -> replacement
                        | _ :: tail ->
                            let tail = replacement
                            in consume(tail)(replacement)(remaining - 1)
            in consume(["a"])(["b"])(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("consume");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        HasRuntimeManagedListOwnership(instructions).ShouldBeFalse(
            "A same-named let binding is not the tail extracted from the original parameter.");
    }

    [Test]
    public void TCO_pattern_shadowed_consumed_tail_does_not_enable_runtime_list_ownership()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            type Holder(A) =
                | Hold(A)
            let recursive consume values holder remaining =
                if remaining <= 0
                then values
                else
                    match values with
                        | [] -> values
                        | _ :: tail ->
                            match holder with
                                | Hold(tail) -> consume(tail)(holder)(remaining - 1)
            in consume(["a"])(Hold(["b"]))(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("consume");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        HasRuntimeManagedListOwnership(instructions).ShouldBeFalse(
            "A same-named nested pattern binding is not the tail extracted from the original parameter.");
    }

    [Test]
    public void TCO_shadowed_self_name_does_not_disqualify_exact_consumed_tail()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive consume values fallback remaining =
                if remaining <= 0
                then values
                else
                    match values with
                        | [] -> fallback
                        | _ :: tail ->
                            if remaining == 1
                            then consume(tail)(fallback)(remaining - 1)
                            else
                                let consume a b c = a
                                in consume(fallback)(fallback)(remaining - 1)
            in consume(["a", "b"])(["fallback"])(2)
            """);
        FunctionOwnershipSummary summary = lowering.GetOwnershipSummaries("consume")
            .Single(candidate => candidate.TcoParamFacts.Any(fact =>
                fact.Shape == TcoSelfCallArgumentShape.ConsumedTail));
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.ConsumedTail);
        instructions.Count(instruction => instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Test]
    public void TCO_exact_self_alias_call_participates_in_consumed_tail_join()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive consume values fallback remaining =
                if remaining <= 0
                then values
                else
                    match values with
                        | [] -> fallback
                        | _ :: tail ->
                            if remaining == 1
                            then consume(tail)(fallback)(remaining - 1)
                            else
                                let consume = consume
                                in consume(fallback)(fallback)(remaining - 1)
            in consume(["a", "b"])(["fallback"])(2)
            """);
        FunctionOwnershipSummary summary = lowering.GetOwnershipSummaries("consume")
            .Single(candidate => candidate.TcoParamFacts.Count > 0);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed,
            "Every live TCO back edge must participate in the canonical positional shape join.");
        instructions.Count(instruction => instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal)).ShouldBe(2,
            "An immutable local alias of the exact recursive function remains a valid TCO back edge.");
        HasRuntimeManagedListOwnership(instructions).ShouldBeFalse(
            "A mixed parameter shape must not inherit consumed-tail runtime ownership.");
    }

    [Test]
    public void TCO_same_named_non_self_alias_disqualifies_borrowable_consumed_tail()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            type Body =
                | x: Int
                | mass: Int

            let inspect values total ignored =
                match values with
                    | [] -> total
                    | _ :: _ -> total + 1
            in let recursive consume values total remaining =
                match values with
                    | [] -> total
                    | Body(x, mass) :: tail ->
                        if remaining > 0
                        then consume(tail)(total + x * mass)(remaining - 1)
                        else
                            let consume = inspect
                            in consume(tail)(total)(0)
            in consume([Body(x = 1, mass = 2), Body(x = 3, mass = 4)])(0)(1)
            """);
        FunctionOwnershipSummary summary = lowering.GetOwnershipSummaries("consume")
            .Single(candidate => candidate.TcoParamFacts.Any(fact =>
                fact.Shape == TcoSelfCallArgumentShape.ConsumedTail));
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.ConsumedTail);
        instructions.Count(instruction => instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal)).ShouldBe(1,
            "The same-named alias of another function must remain an ordinary call.");
        ir.Functions.Prepend(ir.EntryFunction)
            .Any(function => function.Instructions.Any(instruction =>
                instruction is IrInst.CopyOutArena
                {
                    Purpose: IrInst.CopyOutPurpose.RcNormalization,
                }))
            .ShouldBeTrue(
            "Passing the extracted tail to an ordinary function is an escape, so the traversal cannot borrow the caller's list graph.");
    }

    [Test]
    public void TCO_differently_named_self_alias_disqualifies_borrowable_consumed_tail()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            type Body =
                | x: Int
                | mass: Int

            let recursive consume values total remaining =
                match values with
                    | [] -> total
                    | Body(x, mass) :: tail ->
                        if remaining > 0
                        then consume(tail)(total + x * mass)(remaining - 1)
                        else
                            let again = consume
                            in again(tail)(total)(0)
            in consume([Body(x = 1, mass = 2), Body(x = 3, mass = 4)])(0)(1)
            """);
        FunctionOwnershipSummary summary = lowering.GetOwnershipSummaries("consume")
            .Single(candidate => candidate.TcoParamFacts.Any(fact =>
                fact.Shape == TcoSelfCallArgumentShape.ConsumedTail));
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.ConsumedTail);
        instructions.Count(instruction => instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal)).ShouldBe(1,
            "Live TCO requires both exact function identity and the recursive binding's source name.");
        ir.Functions.Prepend(ir.EntryFunction)
            .Any(function => function.Instructions.Any(instruction =>
                instruction is IrInst.CopyOutArena
                {
                    Purpose: IrInst.CopyOutPurpose.RcNormalization,
                }))
            .ShouldBeTrue(
                "A differently named alias is an ordinary call, so passing it the tail must disqualify borrowing.");
    }

    [Test]
    public void TCO_duplicate_parameter_names_apply_consumed_tail_to_the_visible_binding_slot()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive consume :
                List(Str) -> List(Str) -> Int -> List(Str) =
                given value -> given value -> given remaining ->
                    if remaining <= 0
                    then value
                    else
                        match value with
                            | [] -> value
                            | _ :: tail -> consume(tail)(tail)(remaining - 1)
            in consume([])(["a", "b"])(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("consume");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.ConsumedTail);
        HasRuntimeManagedListOwnership(instructions).ShouldBeTrue(
            "The positional consumed-tail fact must attach to the visible binding's distinct slot.");
    }

    [Test]
    public void TCO_loop_borrows_consumed_inline_list_tail_without_runtime_RC()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive sum : List(Float) -> Float -> Float = given values -> given total ->
                match values with
                    | [] -> total
                    | value :: tail -> sum(tail)(total + value)
            in sum([1.0, 2.0, 3.0])(0.0)
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
        }).ShouldBeFalse(
                "A tail cursor into an inline-element list can borrow the caller's graph.");
        instructions.Any(instruction => instruction is IrInst.RcDup
        {
            RuntimeManaged: true,
        } or IrInst.RcDrop
        {
            TypeName: "List",
            RuntimeManaged: true,
        }).ShouldBeFalse(
                "A scalar fold should not update list reference counts per element.");
        int backEdgeIndex = instructions.FindLastIndex(instruction =>
            instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal));
        backEdgeIndex.ShouldBeGreaterThan(1);
        instructions[backEdgeIndex - 1].ShouldBeOfType<IrInst.RestoreStackPointer>();
        instructions[backEdgeIndex - 2].ShouldNotBeOfType<IrInst.ReclaimArenaChunks>(
            "A scalar-only frame must not add a redundant arena reset at every element.");
    }

    [Test]
    public void TCO_loop_with_consumed_tuple_head_list_keeps_one_runtime_regime()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive consume : List((Str, Int)) -> Int -> Int = given values -> given total ->
                match values with
                    | [] -> total
                    | (_, value) :: tail -> consume(tail)(total + value)
            in consume [("x", 1), ("y", 2)] 0
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_normalize_list", StringComparison.Ordinal)).ShouldBeTrue();
        RepresentationTestIr.CountOutsideGuards(instructions, instruction => instruction is IrInst.RcDup
        {
            RuntimeManaged: true,
        }).ShouldBe(1,
            "The transferred tail receives one reference before the old list owner is released.");
        instructions.Any(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "Tuple",
            RuntimeManaged: true,
        }).ShouldBeTrue("Releasing the consumed list parent must recursively release its tuple head.");
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell
            or IrInst.CopyOutList { RuntimeManaged: false }).ShouldBeFalse();
    }

    [Test]
    public void TCO_loop_with_consumed_record_head_list_keeps_one_runtime_regime()
    {
        IrProgram ir = LowerProgram(
            """
            type Item =
                | text: Str
                | value: Int

            let recursive consume : List(Item) -> Int -> Int = given values -> given total ->
                match values with
                    | [] -> total
                    | Item(_, value) :: tail -> consume(tail)(total + value)
            in consume [Item(text = "x", value = 1), Item(text = "y", value = 2)] 0
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_normalize_list", StringComparison.Ordinal)).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.RcDup
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The transferred tail receives one reference before the old list owner is released.");
        ReleaseIr.Releases(ir, instructions, "Item").ShouldBeTrue(
            "Releasing the consumed list parent must recursively release its record head.");
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell
            or IrInst.CopyOutList { RuntimeManaged: false }).ShouldBeFalse();
    }

    [Test]
    public void Inferred_consumed_general_head_list_promotes_after_argument_types_resolve()
    {
        IrProgram ir = LowerProgram(
            """
            let formatEntry pair =
                match pair with
                    | (key, (a, b, c, d)) -> key + Ashes.Text.fromInt(a + b + c + d)

            let recursive formatAll pairs acc =
                match pairs with
                    | [] -> acc
                    | head :: tail -> formatAll(tail)(formatEntry(head) :: acc)
            in formatAll([("a", (1, 2, 3, 4)), ("b", (5, 6, 7, 8))])([])
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_normalize_list", StringComparison.Ordinal)).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            HeadCopy: IrInst.ListHeadCopyKind.String,
            RuntimeManaged: true,
        }).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.RcDup { MayBeEmpty: true }).ShouldBeTrue(
            "The resolved consumed tail must gain its independent reference before the old parent drops.");
        instructions.Count(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_tco_exit_transfer_not_selected", StringComparison.Ordinal)).ShouldBe(2,
                "Exactly one matching active parameter transfers; the other parameter follows its exit-drop path.");
    }

    [Test]
    public void TCO_exit_transfers_only_the_returned_runtime_parameter()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive build : Int -> List(Int) -> List(Int) -> List(Int) =
                given n -> given returned -> given discarded ->
                    if n == 0 then returned
                    else build(n - 1)(n :: returned)(n :: discarded)
            in build(5)([])([])
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Count(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_tco_exit_transfer_not_selected", StringComparison.Ordinal)).ShouldBe(2,
                "Exactly one matching active list transfers; the other list follows its exit-drop path.");
        instructions.Any(instruction => instruction is IrInst.CopyOutTcoListCell
            or IrInst.CopyOutList { RuntimeManaged: false, Purpose: not IrInst.CopyOutPurpose.ArenaResultBoundary }).ShouldBeFalse();
    }

    [Test]
    public void TCO_list_pattern_payload_transfer_consumes_parent_once()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive loop : Int -> List(Str) -> Str -> Int = given n -> given values -> given current ->
                if n == 0 then Ashes.Text.byteLength(current)
                else
                    match values with
                        | [] -> loop (n - 1) ["next"] current
                        | head :: _ -> loop (n - 1) ["next"] head
            in loop 5 ["seed"] "initial"
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.RcDup
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The escaping String payload needs its own reference before the list parent is released.");
        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_tco_drop_inactive", StringComparison.Ordinal)).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_tco_exit_drop_inactive", StringComparison.Ordinal)).ShouldBeTrue();
    }

    [Test]
    public void TCO_list_pattern_payload_transfer_preserves_moved_parent()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive loop : Int -> List(Str) -> Int = given n -> given values ->
                if n == 0 then n
                else
                    match values with
                        | [] -> loop (n - 1) ("next" :: values)
                        | head :: _ -> loop (n - 1) (head :: values)
            in loop 5 ["seed"]
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        instructions.Any(instruction => instruction is IrInst.RcDup
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The payload needs its own reference while the parent list moves to the next iteration.");
        instructions.Count(instruction => instruction is IrInst.Label label
            && label.Name.Contains("rc_tco_drop_inactive", StringComparison.Ordinal)).ShouldBe(0,
                "The moved list parent must stay active across the back edge.");
    }

    [Test]
    public void TCO_loop_with_fresh_closure_arg_uses_runtime_ownership()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build : Int -> (Int -> Int) -> Int = given n -> given f ->
                if n == 0 then f 0
                else build (n - 1) (given (x) -> x + n)
            in build 5 (given (x) -> x)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        summary.TcoParamFacts[1].FreshClosureRebuild.ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.MakeClosure
        {
            RuntimeManaged: true,
        }).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "Function",
            RuntimeManaged: true,
        }).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.CopyOutClosure
        {
            RuntimeManaged: false,
        }).ShouldBeFalse();
        instructions.Any(instruction => instruction is IrInst.ReclaimArenaChunks).ShouldBeTrue();
    }

    [Test]
    public void Closure_capturing_entry_normalized_parameter_owns_the_capture_inside_a_runtime_managed_record()
    {
        IrProgram ir = LowerProgram(
            """
            type Box =
                | reader: Int -> Str

            let box (s: Str) =
                Box(reader = given (u: Int) -> s)

            match box("text") with
                | Box { reader = reader } -> Ashes.IO.print(reader(0))
            """);
        IrFunction box = ir.Functions.Single(function => function.Instructions.Any(instruction =>
            instruction is IrInst.AllocAdt { RuntimeManaged: true, FieldCount: 1 }));

        box.Instructions.Any(instruction => instruction is IrInst.Alloc { RuntimeManaged: true, SizeBytes: 8 })
            .ShouldBeTrue("The environment holding the owned string lives on the reference-counted heap.");
        box.Instructions.Any(instruction => instruction is IrInst.MakeClosure { RuntimeManaged: true })
            .ShouldBeTrue("The closure object itself is reference-counted.");
        IrInst.LoadFuncAddr dropperAddress = box.Instructions.OfType<IrInst.LoadFuncAddr>()
            .Single(load => load.FuncLabel.StartsWith("__rc_cdrop_", StringComparison.Ordinal));
        box.Instructions.Any(instruction => instruction is IrInst.StoreMemOffset { OffsetBytes: 24 } store
            && store.Source == dropperAddress.Target)
            .ShouldBeTrue("The closure carries the dropper releasing its captured string.");
        box.Instructions.Count(instruction => instruction is IrInst.CopyOutArena)
            .ShouldBe(1, "Only the entry normalization copies the parameter; the capture moves it.");

        IrFunction dropper = ir.Functions.Single(function =>
            string.Equals(function.Label, dropperAddress.FuncLabel, StringComparison.Ordinal));
        dropper.Instructions.Count(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "String",
            RuntimeManaged: true,
        }).ShouldBe(1, "The dropper releases the captured string exactly once.");

        ir.EntryFunction.Instructions.Any(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "Function",
            RuntimeManaged: true,
        }).ShouldBeTrue("The record's structural release drops the closure as an owned child.");
        ir.EntryFunction.Instructions.Any(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "Box",
            RuntimeManaged: true,
        }).ShouldBeTrue("The caller adopts the record as a reference-counted value.");
    }

    [Test]
    public void TCO_late_resolved_closure_uses_one_runtime_producer_and_balanced_drops()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive loop n text transform =
                if n <= 0
                then transform(text)
                else loop(n - 1)(text + "x")(given value -> value + Ashes.Text.fromInt(n))
            in loop(4)("")(given value -> value)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("loop");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[2].FreshClosureRebuild.ShouldBeTrue();
        instructions.Count(instruction => instruction is IrInst.MakeClosure
        {
            RuntimeManaged: true,
        }).ShouldBe(1,
            "The one closure producer on the back edge must allocate directly into runtime RC.");
        List<int> closureDropSources = [.. instructions
            .OfType<IrInst.RcDrop>()
            .Where(instruction => instruction is { TypeName: "Function", RuntimeManaged: true })
            .Select(instruction => instruction.SourceTemp)];
        closureDropSources.Count(source => instructions.Any(instruction => instruction is IrInst.LoadLocal load && load.Target == source)).ShouldBe(2,
            "The back-edge predecessor and the active exit value each need one guarded drop site.");
        AssertParkedClosuresAreOnlyDrained(instructions, closureDropSources);
        instructions.Count(instruction => instruction is IrInst.CleanupResource
        {
            TypeName: "Function",
        }).ShouldBe(2,
            "Closure resource cleanup must remain paired with both guarded RC drop sites.");
        AssertSingleClosureActiveInitializationBeforeLoop(instructions);
        instructions.Any(instruction => instruction is IrInst.CopyOutClosure).ShouldBeFalse(
            "Late closure placement must not introduce a second arena-to-RC normalization.");
        instructions.Any(instruction => instruction is IrInst.ReclaimArenaChunks).ShouldBeTrue();
    }

    // A back edge that normalizes nothing parks the closure it replaces on a list, which every back
    // edge cuts behind the last cell a round may still reach and the function drains at its return.
    // The only back edge here normalizes and releases the predecessor itself, so the list stays empty:
    // the drop sites of the cut and the drain never run beside the two others.
    private static void AssertParkedClosuresAreOnlyDrained(List<IrInst> instructions, List<int> closureDropSources)
    {
        int backEdge = instructions.FindLastIndex(instruction => instruction is IrInst.Jump jump
            && jump.Target.EndsWith("_body", StringComparison.Ordinal));
        backEdge.ShouldBeGreaterThan(0);
        List<int> drains = [.. Enumerable.Range(0, instructions.Count)
            .Where(index => instructions[index] is IrInst.LoadMemOffset load && closureDropSources.Contains(load.Target))];
        drains.Count(index => index < backEdge).ShouldBe(1, "The back edge drops parked closures at one site, out of the list's cells.");
        drains.Count(index => index > backEdge).ShouldBe(1, "The return drops parked closures at one site, out of the list's cells.");
        instructions.Any(instruction => instruction is IrInst.Alloc { RuntimeManaged: true, SizeBytes: 16 }).ShouldBeFalse(
            "No closure may be parked in a list cell: the back edge released the one it replaced.");
    }

    private static void AssertSingleClosureActiveInitializationBeforeLoop(List<IrInst> instructions)
    {
        HashSet<int> closureDropActiveTemps = instructions
            .OfType<IrInst.JumpIfFalse>()
            .Where(instruction =>
                instruction.Target.Contains("rc_closure_drop_inactive", StringComparison.Ordinal))
            .Select(instruction => instruction.CondTemp)
            .ToHashSet();
        int closureActiveSlot = instructions
            .OfType<IrInst.LoadLocal>()
            .Where(instruction => closureDropActiveTemps.Contains(instruction.Target))
            .Select(instruction => instruction.Slot)
            .Distinct()
            .Single();
        HashSet<int> zeroTemps = instructions
            .OfType<IrInst.LoadConstInt>()
            .Where(instruction => instruction.Value == 0)
            .Select(instruction => instruction.Target)
            .ToHashSet();
        // The slot starts inactive, or adopts the closure its caller handed over: the caller's
        // ownership bit for the argument.
        HashSet<int> argumentOwnershipTemps = instructions
            .OfType<IrInst.LoadArgumentOwnership>()
            .Select(instruction => instruction.Target)
            .ToHashSet();
        HashSet<int> entryStateTemps = instructions
            .OfType<IrInst.AndInt>()
            .Where(instruction => argumentOwnershipTemps.Contains(instruction.Left))
            .Select(instruction => instruction.Target)
            .Concat(zeroTemps)
            .ToHashSet();
        int activeInitializationIndex = instructions.FindIndex(instruction =>
            instruction is IrInst.StoreLocal store
            && store.Slot == closureActiveSlot
            && entryStateTemps.Contains(store.Source));
        activeInitializationIndex.ShouldBeGreaterThanOrEqualTo(0);
        instructions.Count(instruction => instruction is IrInst.StoreLocal store
            && store.Slot == closureActiveSlot
            && entryStateTemps.Contains(store.Source)).ShouldBe(1,
                "Late promotion must splice exactly one entry initialization into the entry prologue.");
        int loopBodyIndex = instructions.FindIndex(instruction => instruction is IrInst.Label label
            && label.Name.Contains("_body", StringComparison.Ordinal));
        activeInitializationIndex.ShouldBeLessThan(loopBodyIndex,
            "The late active local must be initialized on function entry, not on a loop exit path.");
    }

    [Test]
    public void TCO_loop_successor_closure_over_a_let_string_is_counted_and_owns_its_capture()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build : Int -> (Int -> Int) -> Int = given n -> given f ->
                if n == 0 then f 0
                else
                    let text = "value-" + Ashes.Text.fromInt(n)
                    in build(n - 1)(given x -> x + Ashes.Text.byteLength(text))
            in build(5)(given x -> x)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[1].FreshClosureRebuild.ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.CopyOutClosure).ShouldBeFalse(
            "The successor closure is built counted with its capture retained; no copy at the back edge.");
        instructions.Any(instruction => instruction is IrInst.MakeClosure
        {
            RuntimeManaged: true,
        }).ShouldBeTrue();
    }

    [Test]
    public void TCO_closure_handed_on_unchanged_by_one_edge_and_rebuilt_by_another_is_counted()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build : (Int -> Int) -> Int -> Int = given fn -> given remaining ->
                if remaining <= 0
                then fn(0)
                else if remaining == 1
                then build(given value -> value + remaining)(remaining - 1)
                else build(fn)(remaining - 1)
            in build(given value -> value)(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].FreshClosureRebuild.ShouldBeTrue(
            "An edge handing the closure on unchanged leaves the rebuild fact as it is.");
        instructions.Any(instruction => instruction is IrInst.MakeClosure
        {
            RuntimeManaged: true,
        }).ShouldBeTrue();
    }

    [Test]
    public void TCO_same_named_non_self_call_does_not_disqualify_exact_fresh_closure_rebuild()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build :
                Int -> (Int -> Int) -> (Int -> Int) -> Int =
                given remaining -> given fn -> given replacement ->
                    if remaining <= 0
                    then fn(0)
                    else if remaining == 1
                    then build(remaining - 1)(given value -> value + remaining)(replacement)
                    else
                        let build a b c = b(0)
                        in build(remaining - 1)(replacement)(replacement)
            in build(2)(given value -> value)(given value -> value + 1)
            """);
        FunctionOwnershipSummary summary = lowering.GetOwnershipSummaries("build")
            .Single(candidate => candidate.TcoParamFacts.Count > 1
                && candidate.TcoParamFacts[1].FreshClosureRebuild);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.TcoParamFacts[1].Shape.ShouldBe(TcoSelfCallArgumentShape.Mixed);
        instructions.Count(instruction => instruction is IrInst.Jump jump
            && jump.Target.Contains("_body", StringComparison.Ordinal)).ShouldBe(1,
            "Only the exact recursive call participates in the TCO loop.");
        instructions.Any(instruction => instruction is IrInst.MakeClosure
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The ordinary same-named call must not disqualify the exact closure-rebuild edge.");
    }

    [Test]
    public void TCO_duplicate_parameter_names_apply_fresh_closure_rebuild_to_the_visible_binding_slot()
    {
        (Lowering lowering, IrProgram ir) = LowerProgramWithOwnership(
            """
            let recursive build :
                (Int -> Int) -> (Int -> Int) -> Int -> Int =
                given fn -> given fn -> given remaining ->
                    if remaining <= 0
                    then fn(0)
                    else build(fn)(given value -> value + remaining)(remaining - 1)
            in build(given value -> value)(given value -> value + 1)(2)
            """);
        FunctionOwnershipSummary? summary = lowering.GetOwnershipSummary("build");
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        summary.ShouldNotBeNull();
        summary.TcoParamFacts[0].FreshClosureRebuild.ShouldBeFalse();
        summary.TcoParamFacts[1].FreshClosureRebuild.ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.MakeClosure
        {
            RuntimeManaged: true,
        }).ShouldBeTrue(
            "The positional fresh-closure fact must attach to the visible binding's distinct slot.");
    }

    [Test]
    public void TCO_loop_with_inferred_copy_adt_arg_uses_runtime_ownership()
    {
        // TNamedType with copy-type fields: ADT can be shallow-copied.
        var ir = LowerProgram(
            """
            type Box =
                | Box(Int)
            let recursive build = given (n) -> given (acc) ->
                if n == 0 then acc
                else build (n - 1) (Box(n))
            in build 5 (Box(0))
            """);
        List<IrInst> instructions = FindTcoFunction(ir).Instructions;

        // Box has one constructor, so its cell is tagless: one payload word, no tag word.
        instructions.Any(instruction => instruction is IrInst.CopyOutArena
        {
            StaticSizeBytes: 8,
            RuntimeManaged: true,
        }).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.CopyOutArena
        {
            RuntimeManaged: false,
        }).ShouldBeFalse();
        instructions.Any(instruction => instruction is IrInst.RcDrop
        {
            TypeName: "Box",
            RuntimeManaged: true,
        }).ShouldBeTrue();
    }

    [Test]
    public void CopyOutTcoListCell_instruction_has_correct_fields()
    {
        var inst = new IrInst.CopyOutTcoListCell(
            7, 3, IrInst.ListHeadCopyKind.String, IrInst.CopyOutPurpose.ArenaTcoCompaction);
        inst.DestTemp.ShouldBe(7);
        inst.SrcTemp.ShouldBe(3);
        inst.HeadCopy.ShouldBe(IrInst.ListHeadCopyKind.String);

        var innerInst = new IrInst.CopyOutTcoListCell(
            10, 5, IrInst.ListHeadCopyKind.InnerList, IrInst.CopyOutPurpose.ArenaTcoCompaction);
        innerInst.HeadCopy.ShouldBe(IrInst.ListHeadCopyKind.InnerList);
        innerInst.Purpose.ShouldBe(IrInst.CopyOutPurpose.ArenaTcoCompaction);
    }

    [Test]
    public void CopyOutList_instruction_records_inline_head_copy()
    {
        var inst = new IrInst.CopyOutList(
            7,
            3,
            IrInst.ListHeadCopyKind.Inline,
            RuntimeManaged: false,
            IrInst.CopyOutPurpose.IndependentClone);
        inst.HeadCopy.ShouldBe(IrInst.ListHeadCopyKind.Inline);
    }

    // --- Copy-out for String scope results ---

    [Test]
    public void Fresh_string_result_let_with_owned_binding_uses_runtime_managed_allocation()
    {
        // let s = "hello" in s + " world"
        // The fresh body result is independent of the arena and survives its reset directly.
        var ir = LowerProgram("let s = \"hello\" in s + \" world\"");
        var insts = ir.EntryFunction.Instructions;

        insts.Any(instruction => instruction is IrInst.ConcatStr { RuntimeManaged: true }).ShouldBeTrue(
            "The escaping concatenation should allocate through runtime RC.");
        HasCopyOutArena(insts).ShouldBeFalse(
            "A runtime-managed string result should not be copied out of the arena.");
    }

    [Test]
    public void Fresh_string_result_let_with_owned_binding_reclaims_scope_without_copy_out()
    {
        var ir = LowerProgram("let s = \"hello\" in s + \" world\"");
        var insts = ir.EntryFunction.Instructions;

        HasRestoreArenaState(insts).ShouldBeTrue(
            "The arena scope should still be reset after producing an independent RC result.");
        HasCopyOutArena(insts).ShouldBeFalse(
            "Resetting a scope with an independent RC result should not require copy-out.");
    }

    [Test]
    public void Mixed_branch_string_result_normalizes_static_arm_to_runtime_ownership()
    {
        var ir = LowerProgram(
            """
            let final =
                let prefix = "outer" in
                let text =
                    match 1 with
                        | 1 ->
                            let suffix = "inner" in
                            prefix + suffix
                        | _ -> "bad"
                in text
            in Ashes.Text.byteLength(final)
            """);
        var instructions = ir.EntryFunction.Instructions;

        instructions.Count(instruction =>
            instruction is IrInst.CopyOutArena { RuntimeManaged: true }).ShouldBe(1,
            "The interned fallback arm should be copied once into the match's uniform RC ownership contract.");
        CountRestoreCopyOutArenaReclaimSequences(instructions).ShouldBe(0,
            "After branch normalization, the match result should cross both enclosing arena resets without legacy copy-out.");
        instructions.Any(instruction =>
            instruction is IrInst.RcDrop { TypeName: "String", RuntimeManaged: true }).ShouldBeTrue(
            "The normalized match result must retain a final RC drop.");
    }

    [Test]
    public void Nested_fresh_string_result_remains_runtime_managed_across_enclosing_scopes()
    {
        var ir = LowerProgram(
            """
            let prefix = "outer" in
            let suffix = "inner" in
            prefix + suffix
            """);
        var instructions = ir.EntryFunction.Instructions;

        instructions.Any(instruction => instruction is IrInst.ConcatStr { RuntimeManaged: true }).ShouldBeTrue();
        CountRestoreCopyOutArenaReclaimSequences(instructions).ShouldBe(0,
            "Runtime-management provenance should survive the inner scope result slot and both arena resets.");
    }

    [Test]
    public void Late_promoted_affine_string_exit_has_uniform_runtime_ownership()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive build partial i output =
                if i <= 0
                then
                    if partial
                    then output + "z"
                    else output
                else build(partial)(i - 1)(output + "xx")

            Ashes.Text.byteLength(build(false)(3000)(""))
            """);
        IrFunction tcoFunction = FindTcoFunction(ir);

        tcoFunction.Instructions.Any(instruction =>
            instruction is IrInst.ConcatStrTip { RuntimeManaged: true }).ShouldBeTrue(
            "The affine back-edge must consume and transfer its runtime-managed accumulator.");
        tcoFunction.Instructions.Any(instruction =>
            instruction is IrInst.ConcatStr { RuntimeManaged: true }).ShouldBeTrue(
            "The fresh exit arm must match the direct accumulator arm's RC ownership.");
    }

    [Test]
    public void Continuing_path_string_read_keeps_the_non_affine_concat_path()
    {
        IrProgram ir = LowerProgram(
            """
            let recursive build remaining output =
                if remaining <= 0
                then output
                else
                    if Ashes.Text.byteLength(output) > 0
                    then build(remaining - 1)(output + "x")
                    else build(remaining - 1)(output + "y")

            Ashes.Text.byteLength(build(3)(""))
            """);
        IrFunction tcoFunction = FindTcoFunction(ir);

        tcoFunction.Instructions.Any(instruction =>
            instruction is IrInst.ConcatStrTip).ShouldBeFalse(
            "A continuing-path aliasing read must keep string appends off the in-place reservation path.");
        tcoFunction.Instructions.Any(instruction =>
            instruction is IrInst.ConcatStr).ShouldBeTrue();
    }

    [Test]
    public void String_body_let_without_owned_binding_does_not_emit_CopyOutArena()
    {
        // let x = 42 in "hello" — x is Int (not owned), no heap to reclaim.
        // Copy-out requires at least one owned value in scope.
        var ir = LowerProgram("let x = 42 in \"hello\"");
        var insts = ir.EntryFunction.Instructions;

        HasCopyOutArena(insts).ShouldBeFalse(
            "String result with no owned bindings should NOT emit CopyOutArena.");
        HasRestoreArenaState(insts).ShouldBeFalse(
            "String result with no owned bindings should NOT emit RestoreArenaState.");
    }

    [Test]
    public void Fresh_list_body_let_uses_runtime_managed_allocation()
    {
        var ir = LowerProgram("let s = \"hello\" in [1, 2, 3]");
        var instructions = ir.EntryFunction.Instructions;

        instructions.Any(instruction => instruction is IrInst.Alloc { RuntimeManaged: true }).ShouldBeTrue(
            "The fresh list result should allocate through runtime RC.");
        instructions.Any(instruction => instruction is IrInst.CopyOutList).ShouldBeFalse(
            "A runtime-managed list should not be deep-copied at scope exit.");
    }

    [Test]
    public void Fresh_bytes_and_bigint_bodies_avoid_arena_copy_out()
    {
        IrProgram bytes = LowerProgram("let marker = \"owned\" in Ashes.Byte.u16Le(258u16)");
        IrProgram bigInt = LowerProgram("let marker = \"owned\" in Ashes.Number.BigInt.fromInt(42)");

        bytes.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.BytesU16Le { RuntimeManaged: true }).ShouldBeTrue();
        bigInt.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.BigIntFromInt { RuntimeManaged: true }).ShouldBeTrue();
        foreach (IrProgram ir in new[] { bytes, bigInt })
        {
            HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeTrue();
            HasCopyOutArena(ir.EntryFunction.Instructions).ShouldBeFalse(
                "An independent runtime-managed scalar heap result should survive the scope reset directly.");
        }
    }

    [Test]
    public void Fresh_tuple_and_record_bodies_survive_scope_reset_through_runtime_rc()
    {
        IrProgram tuple = LowerProgram("let marker = \"owned\" in (40, 2)");
        IrProgram record = LowerProgram(
            """
            type Point =
                | x: Int
                | y: Int
            let marker = "owned" in Point(x = 40, y = 2)
            """);

        tuple.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.Alloc { RuntimeManaged: true }).ShouldBeTrue();
        record.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.AllocAdt { RuntimeManaged: true }).ShouldBeTrue();
        foreach (IrProgram ir in new[] { tuple, record })
        {
            HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeTrue();
            HasCopyOutArena(ir.EntryFunction.Instructions).ShouldBeFalse();
        }
    }

    [Test]
    public void Borrowed_pointer_tuple_body_remains_arena_managed()
    {
        IrProgram ir = LowerProgram("let text = Ashes.Text.fromInt(42) in (text, 2)");

        ir.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.Alloc { RuntimeManaged: true }).ShouldBeFalse(
            "A tuple borrowing an existing pointer child must not be promoted to an owning RC graph.");
    }

    [Test]
    public void Fresh_builtin_result_bodies_survive_scope_reset_through_runtime_rc()
    {
        IrProgram scalar = LowerProgram("let marker = \"owned\" in Ashes.Text.parseInt(\"42\")");
        IrProgram bigInt = LowerProgram("let marker = \"owned\" in Ashes.Text.parseBigInt(\"42\")");
        IrProgram uncons = LowerProgram("let marker = \"owned\" in Ashes.Text.uncons(\"hi\")");

        scalar.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.TextParseInt { RuntimeManaged: true }).ShouldBeTrue();
        bigInt.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.BigIntFromString { RuntimeManaged: true }).ShouldBeTrue();
        uncons.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.TextUncons { RuntimeManaged: true }).ShouldBeTrue();
        foreach (IrProgram ir in new[] { scalar, bigInt, uncons })
        {
            HasRestoreArenaState(ir.EntryFunction.Instructions).ShouldBeTrue();
            HasCopyOutArena(ir.EntryFunction.Instructions).ShouldBeFalse();
        }
    }

    [Test]
    public void CopyOutArena_instruction_has_correct_fields()
    {
        var inst = new IrInst.CopyOutArena(
            7, 3, -1, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone);
        inst.DestTemp.ShouldBe(7);
        inst.SrcTemp.ShouldBe(3);
        inst.StaticSizeBytes.ShouldBe(-1);

        var fixedInst = new IrInst.CopyOutArena(
            10, 5, 16, RuntimeManaged: false, IrInst.CopyOutPurpose.ArenaTcoCompaction);
        fixedInst.StaticSizeBytes.ShouldBe(16);
        fixedInst.Purpose.ShouldBe(IrInst.CopyOutPurpose.ArenaTcoCompaction);
    }

    [Test]
    public void CopyOutList_instruction_has_correct_fields()
    {
        var inst = new IrInst.CopyOutList(
            7,
            3,
            IrInst.ListHeadCopyKind.Inline,
            RuntimeManaged: false,
            IrInst.CopyOutPurpose.IndependentClone);
        inst.DestTemp.ShouldBe(7);
        inst.SrcTemp.ShouldBe(3);
    }

    [Test]
    public void CopyOutClosure_instruction_has_correct_fields()
    {
        var inst = new IrInst.CopyOutClosure(
            7, 3, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization);
        inst.DestTemp.ShouldBe(7);
        inst.SrcTemp.ShouldBe(3);
        inst.RuntimeManaged.ShouldBeTrue();
        inst.Purpose.ShouldBe(IrInst.CopyOutPurpose.RcNormalization);
    }

    [Test]
    public void Copy_out_emitters_classify_RC_and_region_boundaries()
    {
        IrProgram ordinary = LowerProgram(
            """
            let choose : List(Int) -> List(Int) = given source ->
                let marker = "owned" in source
            let result = choose([1, 2, 3])
            match result with | [] -> 0 | head :: _ -> head
            """);
        // A function an async body calls returns before the body can suspend, so it is ordinary code:
        // its list result is counted. The body completes at once and owns no counted value, so it asks
        // for the result's arena form, and the callee has to release the counted list it copied.
        IrProgram taskScrutinee = LowerProgram(
            """
            let choose : List(Int) -> List(Int) = given source ->
                let marker = "owned" in source
            let pending = async(match choose([1, 2, 3]) with | [] -> 0 | head :: _ -> head)
            pending
            """);
        IrProgram taskLet = LowerProgram(
            """
            let choose : List(Int) -> List(Int) = given source ->
                let marker = "owned" in source
            let pending = async(let chosen = choose([1, 2, 3]) in match chosen with | [] -> 0 | head :: _ -> head)
            pending
            """);
        IrProgram clone = LowerProgram(
            """
            let original = [1, 2, 3]
            let copied = Ashes.Internal.deepCopy(original)
            match copied with | [] -> 0 | head :: _ -> head
            """);

        CopyOutInstructions(ordinary).All(IsCountedOrResultBoundaryCopy).ShouldBeTrue();
        foreach (IrProgram task in new[] { taskScrutinee, taskLet })
        {
            CopyOutInstructions(task.Functions).All(IsCountedOrResultBoundaryCopy).ShouldBeTrue(
                "A function an async body calls copies like ordinary code, with no region boundary.");
            CopyOutInstructions(task).Any(instruction => instruction is IrInst.CopyOutList
            {
                RuntimeManaged: true,
                Purpose: IrInst.CopyOutPurpose.RcNormalization,
            }).ShouldBeTrue("The callee's list result is counted.");
            AssertCompletedTaskBodyAsksForTheArenaList(task);
        }

        CopyOutInstructions(clone).Any(instruction => instruction switch
        {
            IrInst.CopyOutArena { Purpose: IrInst.CopyOutPurpose.IndependentClone } => true,
            IrInst.CopyOutList { Purpose: IrInst.CopyOutPurpose.IndependentClone } => true,
            IrInst.CopyOutClosure { Purpose: IrInst.CopyOutPurpose.IndependentClone } => true,
            _ => false,
        }).ShouldBeTrue("The explicit deep-copy primitive must remain distinguishable from relocation.");
    }

    [Test]
    public void Task_bearing_TCO_callee_keeps_a_counted_accumulator_and_releases_it_behind_the_arena_result()
    {
        // The loop an async body calls is ordinary code: its accumulator is counted and the back edge
        // compacts no arena cell. The body that called it completes at once and asks for the result's
        // arena form, so the loop has to release the counted list it copied.
        IrProgram taskScrutinee = LowerProgram(
            """
            let recursive build : Int -> List(Str) -> List(Str) = given n -> given values ->
                if n <= 0 then values
                else build(n - 1)("value" :: values)
            let pending = async(match build(3)([]) with | [] -> 0 | _ :: _ -> 1)
            pending
            """);
        IrProgram taskLet = LowerProgram(
            """
            let recursive build : Int -> List(Str) -> List(Str) = given n -> given values ->
                if n <= 0 then values
                else build(n - 1)("value" :: values)
            let pending = async(let built = build(3)([]) in match built with | [] -> 0 | _ :: _ -> 1)
            pending
            """);

        foreach (IrProgram task in new[] { taskScrutinee, taskLet })
        {
            CopyOutInstructions(task.Functions).All(IsCountedOrResultBoundaryCopy).ShouldBeTrue(
                "A loop an async body calls compacts no arena accumulator and crosses no region boundary.");
            CopyOutInstructions(task).Any(instruction => instruction is IrInst.CopyOutList
            {
                RuntimeManaged: true,
                Purpose: IrInst.CopyOutPurpose.RcNormalization,
            }).ShouldBeTrue("The loop's list parameter is counted.");
            AssertCompletedTaskBodyAsksForTheArenaList(task);
        }
    }

    [Test]
    public void Closure_with_supported_capture_graph_emits_environment_normalizer()
    {
        IrProgram ir = LowerProgram(
            "let make source = given x -> Ashes.Text.byteLength(source) + x in make(\"value\")");
        IrFunction normalizer = ir.Functions.Single(function =>
            function.Label.EndsWith("$env_normalize", StringComparison.Ordinal));
        IrFunctionOrigin origin = normalizer.Origin
            ?? throw new InvalidOperationException("Missing closure normalizer origin.");
        origin.Kind.ShouldBe(IrFunctionOriginKind.ClosureEnvironmentNormalizer);
        origin.ParentGeneratedLabel.ShouldNotBeNull();
        SourceFunctionOrigin sourceOrigin = origin.Source
            ?? throw new InvalidOperationException("Missing closure normalizer source origin.");
        sourceOrigin.SourceName.ShouldBe("make");
    }

    [Test]
    public void MakeClosure_instruction_has_EnvSizeBytes()
    {
        var inst = new IrInst.MakeClosure(1, "test_lambda", 2, 24);
        inst.Target.ShouldBe(1);
        inst.FuncLabel.ShouldBe("test_lambda");
        inst.EnvPtrTemp.ShouldBe(2);
        inst.EnvSizeBytes.ShouldBe(24);
    }

    [Test]
    public void MakeClosureStack_instruction_has_EnvSizeBytes()
    {
        var inst = new IrInst.MakeClosureStack(1, "test_lambda", 2, 24);
        inst.Target.ShouldBe(1);
        inst.FuncLabel.ShouldBe("test_lambda");
        inst.EnvPtrTemp.ShouldBe(2);
        inst.EnvSizeBytes.ShouldBe(24);
    }

    [Test]
    public void Closure_used_only_as_direct_callee_uses_stack_allocated_closure()
    {
        var ir = LowerProgram(
            """
            let add = given (x) -> x + 1
            in add(41)
            """);
        var instructions = ir.EntryFunction.Instructions;

        instructions.Any(i => i is IrInst.MakeClosureStack).ShouldBeTrue(
            "Direct-callee closure bindings should use MakeClosureStack.");
        instructions.Any(i => i is IrInst.MakeClosure).ShouldBeFalse(
            "The non-escaping closure binding should not use heap-backed MakeClosure.");
    }

    [Test]
    public void Captured_closure_used_only_as_direct_callee_uses_stack_allocated_env_and_closure()
    {
        var ir = LowerProgram(
            """
            let z = 20
            in let addZ = given (x) -> x + z
            in addZ(22)
            """);
        var instructions = ir.EntryFunction.Instructions;

        instructions.Any(i => i is IrInst.AllocStack alloc && alloc.SizeBytes == 8).ShouldBeTrue(
            "Non-escaping captured closures should stack-allocate their environment.");
        instructions.Any(i => i is IrInst.MakeClosureStack).ShouldBeTrue(
            "Non-escaping captured closures should stack-allocate the closure object.");
    }

    [Test]
    public void Immediate_match_scrutinee_uses_stack_allocated_adt()
    {
        var ir = LowerProgram(
            """
            type Box =
                | Box(Int)
            match Box(42) with
            | Box(x) -> x
            """);
        var instructions = ir.EntryFunction.Instructions;

        instructions.Any(i => i is IrInst.AllocAdtStack).ShouldBeTrue(
            "Immediately destructured constructor scrutinees should use AllocAdtStack.");
        instructions.Any(i => i is IrInst.AllocAdt).ShouldBeFalse(
            "Immediate constructor destructuring should avoid heap-backed AllocAdt.");
    }

    [Test]
    public void Let_bound_adt_immediately_destructured_uses_stack_allocated_adt()
    {
        var ir = LowerProgram(
            """
            type Box =
                | Box(Int)
            let box = Box(42)
            in match box with
            | Box(x) -> x
            """);
        var instructions = ir.EntryFunction.Instructions;

        instructions.Any(i => i is IrInst.AllocAdtStack).ShouldBeTrue(
            "Let-bound ADTs that are immediately destructured should use AllocAdtStack.");
    }

    [Test]
    public void List_of_string_does_not_emit_CopyOutList()
    {
        // List(Str) should NOT emit CopyOutList — copying cons cells alone
        // would leave dangling string pointers after arena reclaim.
        var ir = LowerProgram("let s = \"hello\" in [\"a\", \"b\"]");
        ir.EntryFunction.Instructions.Any(i => i is IrInst.CopyOutList).ShouldBeFalse(
            "List(Str) should NOT emit CopyOutList (string elements are not copy types).");
    }

    [Test]
    public void Fresh_nested_list_body_uses_recursive_runtime_management()
    {
        var ir = LowerProgram("let s = \"hello\" in [[1, 2], [3, 4]]");
        var instructions = ir.EntryFunction.Instructions;

        instructions.Count(instruction => instruction is IrInst.Alloc { RuntimeManaged: true }).ShouldBeGreaterThan(2,
            "Both the outer and inner fresh list cells should allocate through runtime RC.");
        instructions.Any(instruction => instruction is IrInst.CopyOutList).ShouldBeFalse(
            "A recursively runtime-managed nested list should not be deep-copied at scope exit.");
    }

    // --- Extended copy-out: ADT ---

    [Test]
    public void Adt_with_copy_type_fields_let_result_uses_runtime_managed_allocation()
    {
        // ADT with Int field: (1 + 1) * 8 = 16 bytes → safe for shallow copy.
        var ir = LowerProgram(
            """
            type Box =
                | Box(Int)
            let s = "hello" in Box(42)
            """);
        var insts = ir.EntryFunction.Instructions;

        insts.Any(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: true }).ShouldBeTrue(
            "The fresh ADT result should allocate through runtime RC.");
        HasCopyOutArena(insts).ShouldBeFalse(
            "A runtime-managed ADT result should not be copied out of the arena.");
    }

    [Test]
    public void Adt_with_multiple_copy_type_fields_avoids_shallow_copy_out()
    {
        // ADT with 2 Int fields: (1 + 2) * 8 = 24 bytes.
        var ir = LowerProgram(
            """
            type Pair =
                | Pair(Int, Int)
            let s = "hello" in Pair(1)(2)
            """);
        var insts = ir.EntryFunction.Instructions;

        insts.Any(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: true }).ShouldBeTrue();
        HasCopyOutArena(insts).ShouldBeFalse(
            "Pair(Int, Int) should survive the scope reset through its RC allocation.");
    }

    [Test]
    public void Adt_nullary_constructor_let_result_uses_runtime_managed_allocation()
    {
        // Nullary ADT: (1 + 0) * 8 = 8 bytes → safe (just a tag, no pointers).
        var ir = LowerProgram(
            """
            type Color =
                | Red
                | Green
                | Blue
            let s = "hello" in Red
            """);
        var insts = ir.EntryFunction.Instructions;

        insts.Any(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: true }).ShouldBeTrue(
            "The escaping nullary constructor should allocate through runtime RC.");
        HasCopyOutArena(insts).ShouldBeFalse();
    }

    [Test]
    public void Adt_nullary_constructor_avoids_shallow_copy_out()
    {
        // All-nullary ADT: (1 + 0) * 8 = 8 bytes.
        var ir = LowerProgram(
            """
            type Color =
                | Red
                | Green
                | Blue
            let s = "hello" in Red
            """);
        var insts = ir.EntryFunction.Instructions;

        insts.Any(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: true }).ShouldBeTrue();
        HasCopyOutArena(insts).ShouldBeFalse(
            "A nullary RC result should survive the scope reset without shallow copy-out.");
    }

    [Test]
    public void Adt_with_string_field_does_not_emit_CopyOutArena()
    {
        // ADT with Str field: the field is a pointer to a string that may be in the
        // freed arena region → not safe for shallow copy.
        var ir = LowerProgram(
            """
            type Named =
                | Named(Str)
            let s = "hello" in Named("world")
            """);
        var insts = ir.EntryFunction.Instructions;

        HasCopyOutArena(insts).ShouldBeFalse(
            "ADT(Str) result should NOT emit CopyOutArena (pointer field).");
    }

    [Test]
    public void Adt_with_variable_arity_constructors_does_not_emit_CopyOutArena()
    {
        // Maybe: None (0 fields) vs Some (1 field) — variable arity → not safe for
        // static-size copy.
        var ir = LowerProgram(
            """
            type Box =
                | Box(Int)
            let s = "hello" in match Box(1) with | Box(x) -> Some(x)
            """);
        var insts = ir.EntryFunction.Instructions;

        // The result type is Maybe(Int) — None has 0 fields, Some has 1 field.
        // Variable arity means we can't determine a static copy size.
        HasCopyOutArena(insts).ShouldBeFalse(
            "ADT with variable-arity constructors should NOT emit CopyOutArena.");
    }

    [Test]
    public void Closure_let_result_uses_runtime_ownership_without_CopyOutClosure()
    {
        // A fresh closure with no owned pointer captures can escape as an RC-managed value.
        var ir = LowerProgram("let s = \"hello\" in given (y) -> y + 1");
        ir.EntryFunction.Instructions.Any(i => i is IrInst.MakeClosure { RuntimeManaged: true }).ShouldBeTrue();
        ir.EntryFunction.Instructions.Any(i => i is IrInst.CopyOutClosure).ShouldBeFalse(
            "An RC closure should survive directly instead of using shallow closure copy-out.");
    }

    [Test]
    public void List_of_int_let_result_avoids_CopyOutList()
    {
        var ir = LowerProgram("let s = \"hello\" in [1, 2, 3]");
        var instructions = ir.EntryFunction.Instructions;

        instructions.Any(instruction => instruction is IrInst.Alloc { RuntimeManaged: true }).ShouldBeTrue();
        instructions.Any(instruction => instruction is IrInst.CopyOutList).ShouldBeFalse(
            "List(Int) should survive through its RC cells instead of a deep arena copy-out.");
    }

    [Test]
    public void List_literal_tests_only_the_tail_a_static_head_left_in_the_arena()
    {
        IrProgram ir = LowerProgram(
            """
            let labels x = ["static", Ashes.Text.fromInt(x), "other", Ashes.Text.fromInt(x + 1)]
            match labels(1) with | [] -> 0 | head :: _ -> Ashes.Text.byteLength(head)
            """);
        IrFunction labels = ir.Functions.Single(function =>
            function.Instructions.Count(instruction => instruction is IrInst.Alloc { SizeBytes: 16 }) == 4);

        labels.Instructions.Count(instruction => instruction is IrInst.Alloc { SizeBytes: 16, RuntimeManaged: true }).ShouldBe(4,
            "A static head over a reference-counted cell is reference counted too, so the whole literal is.");
        labels.Instructions.Count(instruction => instruction is IrInst.IsReferenceCounted).ShouldBe(0,
            "Every tail is the empty list or a cell just allocated in the reference-counted region, so none is tested.");
    }

    [Test]
    public void Borrowed_list_result_normalizes_to_runtime_ownership_at_scope_exit()
    {
        IrProgram ir = LowerProgram(
            """
            let choose : List(Int) -> List(Int) = given source -> let marker = "owned" in source
            let result = choose([1, 2, 3])
            match result with | [] -> 0 | head :: _ -> head
            """);

        ir.Functions.Any(function => function.Instructions.Any(instruction =>
            instruction is IrInst.CopyOutList { RuntimeManaged: true })).ShouldBeTrue(
                "A borrowed list crossing a reclaimed lexical scope should become an RC-owned spine.");
        ir.Functions.SelectMany(function => function.Instructions).Any(instruction =>
            instruction is IrInst.CopyOutList { RuntimeManaged: false, Purpose: not IrInst.CopyOutPurpose.ArenaResultBoundary }).ShouldBeFalse();
        ir.EntryFunction.Instructions.Any(instruction =>
            instruction is IrInst.RcDrop { TypeName: "List", RuntimeManaged: true }).ShouldBeTrue();
    }

    [Test]
    public void Let_bound_call_result_forwarded_through_borrow_into_constructor_avoids_redundant_copy_out()
    {
        // Regression test for the real closed blind spot this benchmark's own investigation
        // traced fannkuch-redux's dominant remaining leak to: the exact shape here (a helper call's
        // result bound via `let`, then read once more to build a curried-constructor argument, inside
        // a TCO loop's non-base-case branch) is a scaled-down version of fannkuch-redux's own
        // `let count2 = setAt(r)(cr)(count) in Continue(S(perm2)(count2))(r)`.
        //
        // LowerVar's Borrow branch recorded the pre-borrow temp as runtime-managed under the full
        // `runtimeManagedResult` condition (ownerInfo.RuntimeManaged, TCO param slots, or TCO pattern
        // aliases) but only recorded the POST-borrow temp — the one actually used from that point on —
        // under the much narrower `transfersRuntimeReference` (TCO-pattern-alias-only) condition. A
        // let-bound call result that is genuinely runtime-managed (via ownerInfo, not a TCO alias) lost
        // that fact the moment it was read again through a Borrow, so the call-argument lowering at the
        // constructor site could not see it was already safely RC-managed and took the defensive
        // CopyOutList path instead of reusing it directly.
        //
        // Verified via git stash that this assertion fails without the fix (2 RuntimeManaged
        // CopyOutList instructions instead of 1) and that the full fannkuch-redux N=11 benchmark's
        // measured peak RSS drops from ~46.1 GB to ~27.4 GB with this exact fix, correctness
        // (checksum/Pfannkuchen output) unchanged.
        var ir = LowerProgram(
            """
            let recursive setAt i v xs =
                match xs with
                    | [] -> []
                    | h :: t ->
                        if i == 0
                        then v :: t
                        else h :: setAt(i - 1)(v)(t)
            type Step =
                | Done
                | Continue(List(Int), Int)
            let recursive loop r count =
                if r == 0
                then Done
                else
                    let count2 = setAt(r)(r)(count)
                    in Continue(count2)(r)
            in loop(3)([0, 0, 0, 0])
            """);
        var all = ir.Functions.SelectMany(f => f.Instructions).ToList();
        int copyOutManaged = all.Count(i => i is IrInst.CopyOutList { RuntimeManaged: true });
        copyOutManaged.ShouldBe(1,
            "The let-bound setAt(...) result forwarded through a Borrow into Continue's constructor "
                + "argument should be recognized as already runtime-managed and reused directly, not "
                + "defensively copied out a second time.");
    }

    [Test]
    public void Call_returning_fresh_adt_uses_direct_runtime_ownership()
    {
        // wrap's body Box(x) no longer resolves through the direct known-function-result fast path:
        // FunctionResultProvenance's terminal-arm classifier does not treat a bare parameter argument
        // to a constructor as automatically fresh, even though x is a
        // copy-typed Int here where aliasing genuinely cannot matter — this classifier has no type
        // information (it runs in a pre-lowering, whole-program AST pass, before x's type is known), so
        // it cannot distinguish "x is an Int" from "x is a Tree" at this call site. Treating ANY
        // consumed-parameter argument as fresh regardless of type was tried and caused a real
        // use-after-free-shaped bug (reuse_result_alias_move_elision.ash printed 0 0 0 instead of
        // 15 7 207, because a HEAP-typed consumed parameter folded into a fresh construction this way
        // let the caller's arena-reclaim-without-copy path invalidate it) — so this is conservative in
        // the safe direction here too. The construction site itself is unaffected (a completely separate,
        // type-aware, already-existing classifier decides AllocAdt's own RuntimeManaged bit), and the
        // call now takes the defensive copy-out path instead of the direct-ownership fast path — both
        // are correct, this only asserts the (now conservative) shape.
        var ir = LowerProgram(
            """
            type Box =
                | Box(Int)
            let wrap = given (x) -> Box(x)
            in wrap(42)
            """);
        var instructions = ir.EntryFunction.Instructions;
        var lastCallIdx = instructions.FindLastIndex(i => i is IrInst.CallClosure);
        lastCallIdx.ShouldBeGreaterThan(-1, "Program should contain a CallClosure.");

        var afterCall = instructions.Skip(lastCallIdx + 1).ToList();
        afterCall.Any(i => i is IrInst.RestoreArenaState).ShouldBeTrue(
            "RestoreArenaState should appear after CallClosure for ADT(Int) result.");
        ir.Functions.SelectMany(function => function.Instructions).Any(instruction =>
            instruction is IrInst.AllocAdt { RuntimeManaged: true }).ShouldBeTrue();
    }

    // --- Per-call arena watermarks ---

    [Test]
    public void Call_returning_int_emits_SaveArenaState_and_RestoreArenaState()
    {
        // mul(10)(32) returns Int — per-call watermark should save+restore around the ordinary
        // closure call independently of trait-backed operator lowering inside the callee.
        var ir = LowerProgram(
            """
            let mul = given (x) -> given (y) -> x * y
            in mul(10)(32)
            """);
        var instructions = ir.EntryFunction.Instructions;

        // There should be a CallClosure (for the function call)
        instructions.Any(i => i is IrInst.CallClosure).ShouldBeTrue(
            "Program should contain at least one CallClosure.");

        // Find the CallClosure instructions and check that they are bracketed
        // by SaveArenaState ... RestoreArenaState (per-call watermark)
        var callIdx = instructions.FindIndex(i => i is IrInst.CallClosure);
        var savesBefore = instructions.Take(callIdx)
            .Where(i => i is IrInst.SaveArenaState).ToList();
        savesBefore.Count.ShouldBeGreaterThan(0,
            "SaveArenaState should appear before the first CallClosure.");

        var lastCallIdx = instructions.FindLastIndex(i => i is IrInst.CallClosure);
        var restoresAfter = instructions.Skip(lastCallIdx + 1)
            .Where(i => i is IrInst.RestoreArenaState).ToList();
        restoresAfter.Count.ShouldBeGreaterThan(0,
            "RestoreArenaState should appear after the last CallClosure for Int result.");
    }

    [Test]
    public void Call_returning_int_has_matching_save_restore_slots()
    {
        var ir = LowerProgram(
            """
            let inc = given (x) -> x + 1
            in inc(5)
            """);
        var instructions = ir.EntryFunction.Instructions;
        var callIdx = instructions.FindIndex(i => i is IrInst.CallClosure);

        // Find the SaveArenaState immediately before the call chain
        var saveBefore = instructions.Take(callIdx)
            .OfType<IrInst.SaveArenaState>().Last();
        var lastCallIdx = instructions.FindLastIndex(i => i is IrInst.CallClosure);
        var restoreAfter = instructions.Skip(lastCallIdx + 1)
            .OfType<IrInst.RestoreArenaState>().First();

        saveBefore.CursorLocalSlot.ShouldBe(restoreAfter.CursorLocalSlot);
        saveBefore.EndLocalSlot.ShouldBe(restoreAfter.EndLocalSlot);
    }

    [Test]
    public void Call_returning_static_string_uses_runtime_ownership_normalization()
    {
        var ir = LowerProgram(
            """
            let toString = given (x) -> "result"
            in toString(42)
            """);
        var instructions = ir.EntryFunction.Instructions;
        instructions.Any(i => i is IrInst.CallClosure).ShouldBeTrue(
            "Program should contain a CallClosure.");

        var lastCallIdx = instructions.FindLastIndex(i => i is IrInst.CallClosure);
        var afterCall = instructions.Skip(lastCallIdx + 1).ToList();
        afterCall.Any(i => i is IrInst.RestoreArenaState).ShouldBeTrue(
            "RestoreArenaState should appear after CallClosure for String result.");
        afterCall.Any(i => i is IrInst.CopyOutArena).ShouldBeFalse(
            "The callee should return its normalized RC String without caller-side copy-out.");
        ir.Functions.SelectMany(function => function.Instructions).Count(instruction =>
            instruction is IrInst.CopyOutArena { RuntimeManaged: true }).ShouldBe(1,
            "The static literal should be normalized once at its function-return boundary.");
    }

    [Test]
    public void Call_returning_runtime_string_reclaims_chunks_after_restore()
    {
        var ir = LowerProgram(
            """
            let toString = given (x) -> "result"
            in toString(42)
            """);
        var instructions = ir.EntryFunction.Instructions;
        var lastCallIdx = instructions.FindLastIndex(i => i is IrInst.CallClosure);
        var afterCall = instructions.Skip(lastCallIdx + 1).ToList();

        var restoreIdx = afterCall.FindIndex(i => i is IrInst.RestoreArenaState);
        var reclaimIdx = afterCall.FindIndex(i => i is IrInst.ReclaimArenaChunks);

        restoreIdx.ShouldBeGreaterThanOrEqualTo(0, "RestoreArenaState should be present.");
        reclaimIdx.ShouldBeGreaterThanOrEqualTo(0, "ReclaimArenaChunks should be present.");

        restoreIdx.ShouldBeLessThan(reclaimIdx,
            "The caller should restore before reclaiming its now-independent call window.");
        afterCall.Any(instruction => instruction is IrInst.CopyOutArena).ShouldBeFalse();
    }

    [Test]
    public void Call_returning_int_emits_ReclaimArenaChunks_after_RestoreArenaState()
    {
        // Copy-type result: RestoreArenaState → ReclaimArenaChunks (no CopyOutArena).
        var ir = LowerProgram(
            """
            let inc = given (x) -> x + 1
            in inc(5)
            """);
        var instructions = ir.EntryFunction.Instructions;
        var lastCallIdx = instructions.FindLastIndex(i => i is IrInst.CallClosure);
        var afterCall = instructions.Skip(lastCallIdx + 1).ToList();

        var restoreIdx = afterCall.FindIndex(i => i is IrInst.RestoreArenaState);
        var reclaimIdx = afterCall.FindIndex(i => i is IrInst.ReclaimArenaChunks);

        restoreIdx.ShouldBeGreaterThanOrEqualTo(0, "RestoreArenaState should be present.");
        reclaimIdx.ShouldBeGreaterThanOrEqualTo(0, "ReclaimArenaChunks should be present.");
        restoreIdx.ShouldBeLessThan(reclaimIdx,
            "RestoreArenaState must come before ReclaimArenaChunks.");
    }

    [Test]
    public void Call_returning_list_normalizes_result_to_runtime_ownership_after_call()
    {
        // An opaque arena list result crosses the per-call watermark as a complete RC-owned spine.
        var ir = LowerProgram(
            """
            let id = given (xs) -> xs
            in let result = id([1, 2, 3])
            in match result with | [] -> 0 | head :: _ -> head
            """);
        var instructions = ir.EntryFunction.Instructions;
        var lastCallIdx = instructions.FindLastIndex(i => i is IrInst.CallClosure);
        lastCallIdx.ShouldBeGreaterThan(-1, "Program should contain a CallClosure.");

        var afterCallInstructions = instructions.Skip(lastCallIdx + 1).ToList();
        afterCallInstructions.Any(i => i is IrInst.RestoreArenaState).ShouldBeTrue(
            "List result should trigger per-call RestoreArenaState after CallClosure.");
        afterCallInstructions.Any(i => i is IrInst.CopyOutList { RuntimeManaged: true }).ShouldBeTrue(
            "List result should normalize to runtime ownership after CallClosure.");
        instructions.Any(i => i is IrInst.RcDrop { TypeName: "List", RuntimeManaged: true }).ShouldBeTrue(
            "The normalized call result should be released after its consuming match.");
    }

    [Test]
    public void Call_returning_closure_does_not_emit_CopyOutClosure_after_call()
    {
        // Closure copy-out is disabled until escape analysis is implemented,
        // because env may contain heap pointers that would dangle after reclaim.
        // Arena restoration should still occur for non-copy-out-eligible types.
        var ir = LowerProgram(
            """
            let add = given (x) -> given (y) -> x + y
            in let adder = add(5)
            in adder(10)
            """);
        var instructions = ir.EntryFunction.Instructions;

        // Find the first CallClosure (partial application: add(5))
        var firstCallIdx = instructions.FindIndex(i => i is IrInst.CallClosure);
        firstCallIdx.ShouldBeGreaterThan(-1);

        var afterFirstCall = instructions.Skip(firstCallIdx + 1).ToList();
        afterFirstCall.Any(i => i is IrInst.CopyOutClosure).ShouldBeFalse(
            "Closure result should NOT trigger per-call CopyOutClosure.");
    }

    // --- Helpers ---

    private static IrProgram LowerProgram(string source)
    {
        var diagnostics = new Diagnostics();
        var program = new Parser(source, diagnostics).ParseProgram();
        diagnostics.ThrowIfAny();
        var ir = new Lowering(diagnostics).Lower(program);
        diagnostics.ThrowIfAny();
        return ir;
    }

    private static (Lowering Lowering, IrProgram Program) LowerProgramWithOwnership(string source)
    {
        var diagnostics = new Diagnostics();
        var program = new Parser(source, diagnostics).ParseProgram();
        diagnostics.ThrowIfAny();
        var lowering = new Lowering(diagnostics);
        IrProgram ir = lowering.Lower(program);
        diagnostics.ThrowIfAny();
        return (lowering, ir);
    }

    /// <summary>
    /// Finds the lifted function containing the TCO tail-call jump (the actual TCO loop function).
    /// Identifies by the presence of a Jump instruction targeting a <c>_body</c> label.
    /// <para>
    /// Note: This relies on the label naming convention in <c>Lowering.cs</c> where TCO body
    /// labels are named <c>{functionLabel}_body</c>. If that convention changes, this helper
    /// must be updated accordingly.
    /// </para>
    /// </summary>
    private static IrFunction FindTcoFunction(IrProgram ir)
    {
        return ir.Functions.First(f =>
            f.Instructions.Any(i => i is IrInst.Jump j && j.Target.Contains("_body", StringComparison.Ordinal)));
    }

    private static IEnumerable<IrInst> CopyOutInstructions(IrProgram ir)
        => CopyOutInstructions(ir.Functions.Append(ir.EntryFunction));

    private static IEnumerable<IrInst> CopyOutInstructions(IEnumerable<IrFunction> functions)
    {
        return functions
            .SelectMany(function => function.Instructions)
            .Where(instruction => instruction is IrInst.CopyOutArena
                or IrInst.CopyOutList
                or IrInst.CopyOutClosure
                or IrInst.CopyOutTcoListCell);
    }

    // A copy onto the reference-counted heap, or the copy of a result into the arena a caller asked for.
    private static bool IsCountedOrResultBoundaryCopy(IrInst instruction)
    {
        return instruction switch
        {
            IrInst.CopyOutArena { Purpose: IrInst.CopyOutPurpose.ArenaResultBoundary } => true,
            IrInst.CopyOutList { Purpose: IrInst.CopyOutPurpose.ArenaResultBoundary } => true,
            // An ordinary escape copy at the call boundary carries the value into the caller's
            // window without a region boundary of its own.
            IrInst.CopyOutArena { Purpose: IrInst.CopyOutPurpose.ArenaCallBoundary } => true,
            IrInst.CopyOutList { Purpose: IrInst.CopyOutPurpose.ArenaCallBoundary } => true,
            IrInst.CopyOutClosure { Purpose: IrInst.CopyOutPurpose.ArenaCallBoundary } => true,
            // The arena-boundary closure helper clones the captured environment independently of the
            // counted copy; both forms cross the same call boundary.
            IrInst.CopyOutArena { Purpose: IrInst.CopyOutPurpose.IndependentClone } => true,
            IrInst.CopyOutList { Purpose: IrInst.CopyOutPurpose.IndependentClone } => true,
            IrInst.CopyOutClosure { Purpose: IrInst.CopyOutPurpose.IndependentClone } => true,
            IrInst.CopyOutArena copy => copy.RuntimeManaged
                && copy.Purpose == IrInst.CopyOutPurpose.RcNormalization,
            IrInst.CopyOutList copy => copy.RuntimeManaged
                && copy.Purpose == IrInst.CopyOutPurpose.RcNormalization,
            IrInst.CopyOutClosure copy => copy.RuntimeManaged
                && copy.Purpose == IrInst.CopyOutPurpose.RcNormalization,
            _ => false,
        };
    }

    // The body of an async expression that completes at once is lowered into the function that creates
    // the task and owns no counted value. Its call asks for the arena form of the list it returns, the
    // body holds no counted list in any form, and the callee, once it has copied its counted list for
    // that request, releases it on every path to its return.
    private static void AssertCompletedTaskBodyAsksForTheArenaList(IrProgram program)
    {
        const long arenaResultRequest = 2;
        List<IrInst> body = program.EntryFunction.Instructions;
        int task = body.FindIndex(instruction => instruction is IrInst.CreateCompletedTask);
        task.ShouldBeGreaterThan(0);
        IrInst.CallClosure call = body.Take(task).OfType<IrInst.CallClosure>().Last();
        IrInst.LoadConstInt ownership = body.OfType<IrInst.LoadConstInt>()
            .Single(constant => constant.Target == call.RuntimeManagedArgumentFlagTemp);
        (ownership.Value & arenaResultRequest).ShouldBe(arenaResultRequest, "The body asks its callee for an arena list.");
        // Releasing a counted intermediate closure (a curry stage the call built) is ownership work,
        // not a held counted list; the assertion is about the list the body asks its callee for.
        body.Take(task).Any(instruction => instruction
            is IrInst.Alloc { RuntimeManaged: true }
            or IrInst.CopyOutList { RuntimeManaged: true }
            or IrInst.RcDup { RuntimeManaged: true }
            or IrInst.RcDrop { RuntimeManaged: true, TypeName: not "Function" }).ShouldBeFalse(
            "The body holds no counted list, so it has none to release.");

        // Every function that answers the request with an arena copy of its list releases the counted
        // list it copied on every path to its return; a curried loop and its arena-side twin each answer.
        static bool CopiesListForRequest(IrInst instruction)
            => instruction is IrInst.CopyOutList { RuntimeManaged: false, Purpose: IrInst.CopyOutPurpose.ArenaResultBoundary };
        List<IrFunction> answering = program.Functions
            .Where(function => function.Instructions.Any(CopiesListForRequest))
            .ToList();
        answering.Count.ShouldBeGreaterThan(0);
        foreach (IrFunction callee in answering)
        {
            CountedListIsReleasedOnEveryPathFrom(callee.Instructions,
                callee.Instructions.FindIndex(CopiesListForRequest) + 1).ShouldBeTrue(
                "The callee releases the counted list it copied for the body.");
        }
    }

    // Whether every path from the instruction to the function's return releases a counted list cell.
    private static bool CountedListIsReleasedOnEveryPathFrom(List<IrInst> code, int start)
    {
        // A release walks the list behind a test for the empty list, which has no cell: the label
        // that heads the block holding the release stands for it, so the empty list's path counts.
        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        var releases = new HashSet<int>();
        int blockHead = -1;
        for (int index = 0; index < code.Count; index++)
        {
            if (code[index] is IrInst.Label label)
            {
                labels[label.Name] = index;
                blockHead = index;
            }
            else if (code[index] is IrInst.RcDrop { TypeName: "List", RuntimeManaged: true })
            {
                releases.Add(index);
                releases.Add(blockHead);
            }
        }

        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(start);
        while (pending.Count > 0)
        {
            int index = pending.Pop();
            while (index < code.Count && !releases.Contains(index) && visited.Add(index))
            {
                switch (code[index])
                {
                    case IrInst.Return:
                        return false;
                    case IrInst.Jump jump:
                        index = labels[jump.Target];
                        continue;
                    case IrInst.JumpIfFalse branch:
                        pending.Push(labels[branch.Target]);
                        break;
                    case IrInst.SwitchTag dispatch:
                        pending.Push(labels[dispatch.DefaultLabel]);
                        foreach ((long _, string target) in dispatch.Cases)
                        {
                            pending.Push(labels[target]);
                        }

                        index = code.Count;
                        continue;
                }

                index++;
            }
        }

        return true;
    }

    private static bool HasSaveArenaState(List<IrInst> instructions)
    {
        return instructions.Any(i => i is IrInst.SaveArenaState);
    }

    private static bool HasRestoreArenaState(List<IrInst> instructions)
    {
        return instructions.Any(i => i is IrInst.RestoreArenaState);
    }

    private static bool HasRuntimeManagedListOwnership(List<IrInst> instructions)
        => instructions.Any(instruction => instruction is IrInst.CopyOutList
        {
            RuntimeManaged: true,
        }
            or IrInst.RcDrop
        {
            TypeName: "List",
            RuntimeManaged: true,
        });

    private static bool HasTcoBackEdgeReclaim(List<IrInst> instructions)
    {
        for (int jumpIndex = 1; jumpIndex < instructions.Count; jumpIndex++)
        {
            if (instructions[jumpIndex] is not IrInst.Jump jump
                || !jump.Target.Contains("_body", StringComparison.Ordinal)
                || instructions[jumpIndex - 1] is not IrInst.RestoreStackPointer)
            {
                continue;
            }

            int scanStart = Math.Max(0, jumpIndex - 32);
            for (int i = jumpIndex - 2; i >= scanStart; i--)
            {
                if (instructions[i] is IrInst.ReclaimArenaChunks)
                {
                    return instructions
                        .Skip(scanStart)
                        .Take(i - scanStart)
                        .Any(instruction => instruction is IrInst.RestoreArenaState);
                }
            }
        }

        return false;
    }

    private static bool HasCopyOutArena(List<IrInst> instructions)
    {
        return instructions.Any(i => i is IrInst.CopyOutArena);
    }

    private static int CountRestoreCopyOutArenaReclaimSequences(List<IrInst> instructions)
    {
        int count = 0;
        for (int i = 0; i < instructions.Count - 2; i++)
        {
            if (instructions[i] is IrInst.RestoreArenaState
                && instructions[i + 1] is IrInst.CopyOutArena
                && instructions[i + 2] is IrInst.ReclaimArenaChunks)
            {
                count++;
            }
        }

        return count;
    }

    private static bool HasDropInstruction(List<IrInst> instructions, string typeName)
    {
        return instructions.Any(i => i is IrInst.CleanupResource cleanup && string.Equals(cleanup.TypeName, typeName, StringComparison.Ordinal)
            || i is IrInst.RcDrop drop && string.Equals(drop.TypeName, typeName, StringComparison.Ordinal));
    }
}
