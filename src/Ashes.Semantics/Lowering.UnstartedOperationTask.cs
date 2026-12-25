using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// An operation task bound by a <c>let</c> owns the texts handed to it (Lowering.TaskOwnedText.cs)
/// and releases them at its teardown, which the scheduler runs once the task was started. A task
/// that is never started (<c>let unused = send(sock)(render(x)) in ...</c>, or one awaited in one
/// arm only) is torn down by nobody. The binding keeps such a task in an owned slot of its own
/// kind: released like any owned slot, by the scope's end, by a back edge leaving the scope and by
/// the function's exit, its release runs the task's teardown unless the task has completed. The
/// teardown clears the words it releases, so it runs at most once to effect.
///
/// Only a task the binding's own value created is kept, and only when the name is used as the
/// operand of an <c>await</c> of the same body, as the whole result of a branch of an <c>if</c> or
/// <c>match</c> that is such an operand, or not at all: the code after such an await runs
/// when the task has completed, so a task found not completed was never started. Any other use
/// (handed to a combinator, to `spawn`, to a call, captured by a closure or a nested task body)
/// may leave the task started and pending in the scheduler, and the binding is left as it was
/// (<c>GRC_NO_UNSTARTEDTASKSLOT</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool UnstartedTaskSlotEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNSTARTEDTASKSLOT") is null;

    private readonly Dictionary<Expr.Let, GeneralRcOwnedSlot> _unstartedTaskSlots =
        new(ReferenceEqualityComparer.Instance);

    // Whether the value just lowered is a task HandTextsToOperationTask gave a text and the
    // teardown releasing it: the store of that teardown is the last thing it emits.
    private bool IsOperationTaskOwningTexts(int valueTemp)
        => _inst.Count > 0
            && _inst[^1] is IrInst.StoreMemOffset { OffsetBytes: TaskStructLayout.FrameDropper } store
            && store.BasePtr == valueTemp;

    // The slot's type is that of an inline value: the task is no value of the contract, so every
    // rule deciding by an owned slot's type leaves it alone and the release is the slot's own.
    private void KeepUnstartedOperationTask(Expr.Let let, int valueTemp)
    {
        if (!UnstartedTaskSlotEnabled
            || !GeneralRcEnabled
            || !IsOperationTaskOwningTexts(valueTemp)
            || !AwaitedInPlaceOrUnused(let.Body, let.Name))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, valueTemp));
        var owned = new GeneralRcOwnedSlot(
            ownedSlot,
            new TypeRef.TInt(),
            _tcoCtx ?? _generalRcBackEdgeLoop,
            Branches: [.. _generalRcBranches],
            UnstartedTask: true);
        _generalRcOwnedSlots.Add(owned);
        _unstartedTaskSlots[let] = owned;
    }

    // The scope's end releases the task before the scope's arena range, which holds it, is given
    // back.
    private (int Temp, TypeRef Type) PopChainLetScope(SequentialBindingFrame frame, (int Temp, TypeRef Type) result)
    {
        if (frame.Binding is Expr.Let let && _unstartedTaskSlots.Remove(let, out GeneralRcOwnedSlot? owned))
        {
            EmitUnstartedTaskSlotDrop(owned);
        }

        if (frame.Binding is Expr.Let closed)
        {
            LeaveLetParkingHeads(closed);
        }

        return PopLetScope(result.Temp, result.Type, frame.SuppressArenaReclaim);
    }

    // The owned slots the back edge being emitted releases by the successors it stores. A task
    // among the captured ones, which no successor can name, is released here whatever they hold.
    private List<GeneralRcOwnedSlot> ReleaseUnstartedTasksOfBackEdge()
    {
        if (!_generalRcBackEdgeSlots.TryGetValue(_generalRcBackEdgeId, out List<GeneralRcOwnedSlot>? capturedSlots))
        {
            return [];
        }

        EmitGeneralRcOwnedSlotDrops(capturedSlots.Where(owned => owned.UnstartedTask).ToList());
        return capturedSlots.Where(owned => !owned.UnstartedTask).ToList();
    }

    private void EmitUnstartedTaskSlotDrop(GeneralRcOwnedSlot owned)
    {
        if (owned.SpawnedTask)
        {
            EmitSpawnedTaskSlotDrop(owned);
            return;
        }

        int taskTemp = NewTemp();
        Emit(new IrInst.LoadLocal(taskTemp, owned.Slot));
        string doneLabel = NewLabel("unstarted_task_done");
        Emit(new IrInst.JumpIfFalse(taskTemp, doneLabel));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        int stateTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(stateTemp, taskTemp, TaskStructLayout.StateIndex));
        int completedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(completedTemp, TaskStructLayout.StateCompleted));
        int pendingTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(pendingTemp, stateTemp, completedTemp));
        Emit(new IrInst.JumpIfFalse(pendingTemp, doneLabel));
        Emit(new IrInst.CallKnown(NewTemp(), EnsureOperationTextDropper(), taskTemp, zeroTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    private static bool AwaitedInPlaceOrUnused(Expr body, string name)
    {
        int awaited = 0;
        Stack<Expr> pending = new();
        pending.Push(body);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            switch (expression)
            {
                case Expr.Await { Task: Expr.Var operand } when string.Equals(operand.Name, name, StringComparison.Ordinal):
                    awaited++;
                    continue;
                case Expr.Await { Task: Expr.If or Expr.Match } chosen when ChosenUnstartedTaskEnabled:
                    awaited += CountChosenAwaitOperands(chosen.Task, name, pending);
                    continue;
                case Expr.Lambda or Expr.Handle or Expr.Perform:
                case Expr.Call { Func: Expr.Var { Name: AsyncBindingName } }:
                    continue;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return CountNameOccurrences(body, name) == awaited;
    }

    private static bool ChosenUnstartedTaskEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNSTARTEDTASKCHOSEN") is null;

    // The operand of an `await` choosing between tasks (`await (if c then t else o)`): the name as
    // the whole result of a branch or an arm is the task that `await` starts when the branch is
    // taken, and a task of a branch not taken stays unstarted. The conditions, the scrutinees and
    // every branch that is not a bare name go to `rest` and are scanned like any other expression.
    private static int CountChosenAwaitOperands(Expr operand, string name, Stack<Expr> rest)
    {
        int chosen = 0;
        Stack<Expr> results = new();
        results.Push(operand);
        while (results.Count > 0)
        {
            switch (results.Pop())
            {
                case Expr.Var result when string.Equals(result.Name, name, StringComparison.Ordinal):
                    chosen++;
                    break;
                case Expr.If choice:
                    rest.Push(choice.Cond);
                    results.Push(choice.Then);
                    results.Push(choice.Else);
                    break;
                case Expr.Match { IsLetPattern: false } match:
                    rest.Push(match.Value);
                    foreach (MatchCase arm in match.Cases)
                    {
                        if (arm.Guard is not null)
                        {
                            rest.Push(arm.Guard);
                        }

                        results.Push(arm.Body);
                    }

                    break;
                case Expr other:
                    rest.Push(other);
                    break;
            }
        }

        return chosen;
    }
}
