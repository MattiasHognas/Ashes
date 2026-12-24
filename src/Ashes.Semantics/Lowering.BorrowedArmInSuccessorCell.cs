using Ashes.Frontend;

namespace Ashes.Semantics;

// `opened(n - 1)(Some(if n == 1 then b else given (x) -> x + n))(b)`: the successor's arena cell
// stores what the join yields, and the arm that names the loop's closure parameter `b` (or a
// captured closure) yields it without a reference. The back edge copied the cell and released the
// closure as one the cell held, so the parameter's own reference was gone and its next use read a
// freed closure. A field that names such a closure without a join takes part in no release
// (IsBorrowedBindingChild, IsCapturedChild); of a join's arms the one that ran is known only at run
// time. The cell's stored value is compared with each closure an arm only reads, and with each one
// of the round that a slot of the loop holds under a name (`Some(let c = mk(n) in c)`), and the slot that
// names a parked closure for the release (Lowering.ParkedClosureInSuccessorCell.cs) names that one
// (GRC_NO_BORROWEDARMINSUCCESSORCELL).
public sealed partial class Lowering
{
    private void NoteClosureBorrowedByJoinArm(Expr source, LoweredValue element, LoweredValue stored)
    {
        if (!_loweringTcoBackEdgeArguments
            || Environment.GetEnvironmentVariable("GRC_NO_BORROWEDARMINSUCCESSORCELL") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || source is Expr.Var or Expr.QualifiedVar
            || Prune(element.Type) is not TypeRef.TFun
            || LoopOfCurrentFrame() is not { } loop)
        {
            return;
        }

        List<IrInst> borrowed = ClosuresReadByJoinArms(element.Temp, [.. loop.ParamSlots]);
        borrowed.AddRange(NamedClosureResultSlotsReaching(element.Temp).Select(slot => new IrInst.LoadLocal(-1, slot)));
        if (borrowed.Count == 0)
        {
            return;
        }

        if (!_parkedClosureSlots.TryGetValue((TempNoteScopeKey, stored.Temp), out int borrowedSlot))
        {
            borrowedSlot = NewParkedClosureSlot();
            NoteParkedClosureSlot(stored.Temp, borrowedSlot);
        }

        if (borrowedSlot < 0)
        {
            return;
        }

        foreach (IrInst read in borrowed)
        {
            string otherLabel = NewLabel("join_arm_not_borrowed");
            int closureTemp = NewTemp();
            Emit(read is IrInst.LoadEnv captured
                ? new IrInst.LoadEnv(closureTemp, captured.Index)
                : new IrInst.LoadLocal(closureTemp, ((IrInst.LoadLocal)read).Slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, closureTemp, stored.Temp));
            Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
            Emit(new IrInst.StoreLocal(borrowedSlot, closureTemp));
            Emit(new IrInst.Label(otherLabel));
        }
    }

    // The loop's slots holding a closure its callee handed over and a name was bound to
    // (`Some(let c = mk(n) in c)`), which the value may be: the back edge releases such a slot by what
    // the successors name, so the cell stores the closure without a reference of its own. A slot no
    // name was bound to is settled where the cell stores the closure (SettleKeptClosureResult).
    private List<int> NamedClosureResultSlotsReaching(int temp)
        => _loopKeptClosureResults.TryGetValue(_inst, out Dictionary<int, int>? results)
            ? [.. _generalRcOwnedSlots
                .Where(owned => owned is { Predecessor: false, Binders.Count: > 0 }
                    && results.TryGetValue(owned.Slot, out int resultTemp)
                    && ReachesThroughJoins(temp, resultTemp))
                .Select(owned => owned.Slot)]
            : [];

    // The distinct reads of a loop parameter or a capture that a join's arms store as they are; none
    // for a value that is not read out of a slot several arms store.
    private List<IrInst> ClosuresReadByJoinArms(int joinTemp, HashSet<int> parameterSlots)
    {
        List<IrInst> reads = [];
        HashSet<int> visited = [];
        Stack<int> pending = new([joinTemp]);
        while (pending.Count > 0)
        {
            int current = pending.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            switch (DefinitionOf(current))
            {
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.LoadEnv captured when !reads.Exists(read => read is IrInst.LoadEnv known && known.Index == captured.Index):
                    reads.Add(captured);
                    break;
                case IrInst.LoadLocal parameter when parameterSlots.Contains(parameter.Slot):
                    if (!reads.Exists(read => read is IrInst.LoadLocal known && known.Slot == parameter.Slot))
                    {
                        reads.Add(parameter);
                    }

                    break;
                case IrInst.LoadLocal join:
                    foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == join.Slot))
                    {
                        pending.Push(store.Source);
                    }

                    break;
            }
        }

        return reads;
    }
}
