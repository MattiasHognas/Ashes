using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A tuple holding a closure that the branches of a counted cell's head yield
/// (<c>(match e with | (f, i) -> (f, i + 1)) :: acc</c>). A branch's tuple is an arena value holding
/// references of its own to its parts, and the cell stores a counted copy of it. Written in front of
/// the cell, the tuple is known at the copy and gives its references up behind it; read out of the
/// slot the branches join in, it is not, and they were released by nobody. Each branch makes the copy
/// itself, where its tuple is known, or takes a reference to the tuple it names
/// (<c>GRC_NO_BRANCHEDTUPLEHEAD</c>).
/// </summary>
public sealed partial class Lowering
{
    // By the expression ending a branch of a head being lowered: the request of the head's cell, and
    // the local set to one by a branch that yields a reference of its own.
    private readonly Dictionary<Expr, (LoweredValueRequest Cell, int OwnedSlot)> _branchedHeads = new(ReferenceEqualityComparer.Instance);

    private LoweredValue LowerBranchedTupleHead(Expr element, LoweredValueRequest cell, Func<LoweredValue> lower)
    {
        List<Expr> branches = BranchesOfTupleHead(element, cell);
        if (branches.Count == 0)
        {
            return NormalizeRuntimeManagedListElement(lower(), cell);
        }

        int ownedSlot = NewLocal();
        EmitStoreConstant(ownedSlot, 0);
        foreach (Expr branch in branches)
        {
            _branchedHeads[branch] = (cell, ownedSlot);
        }

        LoweredValue head = lower();
        foreach (Expr branch in branches)
        {
            _branchedHeads.Remove(branch);
        }

        LoweredValue normalized = NormalizeRuntimeManagedListElement(head, cell);
        if (normalized.Temp != head.Temp)
        {
            ReleaseBranchReference(head, ownedSlot);
        }

        return normalized;
    }

    // Every branch builds its tuple or names one, and some branch builds it. A call's result may have
    // an owner already.
    private List<Expr> BranchesOfTupleHead(Expr element, LoweredValueRequest cell)
    {
        List<Expr> branches = [];
        if (Environment.GetEnvironmentVariable("GRC_NO_BRANCHEDTUPLEHEAD") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !CanTestRepresentation
            || !cell.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || cell.RuntimeTcoListTailSlot is null
            || element is not (Expr.If or Expr.Match or Expr.Let))
        {
            return branches;
        }

        CollectFreshEscapeTerminals(element, branches);
        return branches.Exists(branch => branch is Expr.TupleLit) && branches.TrueForAll(branch => branch is Expr.TupleLit or Expr.Var)
            ? branches
            : [];
    }

    private (int Temp, TypeRef Type) OwnBranchedHead(Expr branch, (int Temp, TypeRef Type) lowered)
    {
        if (_branchedHeads.Count == 0
            || !_branchedHeads.TryGetValue(branch, out (LoweredValueRequest Cell, int OwnedSlot) head)
            || Prune(lowered.Type) is not TypeRef.TTuple tuple
            || !HoldsClosurePart(tuple, 0)
            || !CanRuntimeManageTcoListElement(tuple))
        {
            return lowered;
        }

        int ownedTemp;
        if (branch is Expr.TupleLit)
        {
            ownedTemp = NormalizeRuntimeManagedListElement(CreateLoweredValue(lowered.Temp, lowered.Type), head.Cell).Temp;
        }
        else
        {
            ownedTemp = EmitRuntimeManagedTcoDeepCopy(lowered.Temp, tuple);
            MarkRuntimeManagedTemp(ownedTemp, type: tuple);
        }

        EmitStoreConstant(head.OwnedSlot, 1);
        return (ownedTemp, lowered.Type);
    }

    // The join of the branches is not always known to be counted: the cell then retained the tuple as
    // it would a borrowed one, and the branch's own reference is given up.
    private void ReleaseBranchReference(LoweredValue head, int ownedSlot)
    {
        string keptLabel = NewLabel("branched_head_borrowed");
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, ownedSlot));
        Emit(new IrInst.JumpIfFalse(ownedTemp, keptLabel));
        EmitSkipUnlessReferenceCounted(head.Temp, keptLabel);
        EmitRuntimeManagedChildDrop(head.Temp, Prune(head.Type));
        Emit(new IrInst.Label(keptLabel));
    }

    private void EmitStoreConstant(int slot, int value)
    {
        int temp = NewTemp();
        Emit(new IrInst.LoadConstInt(temp, value));
        Emit(new IrInst.StoreLocal(slot, temp));
    }
}
