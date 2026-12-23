using Ashes.Frontend;

namespace Ashes.Semantics;

// An `if` between a let-bound counted closure of a declined type and a call that is given it and
// may return it as it is (`if c then same(k) else k`, `same f = f`). The other branch hands the join
// the arena copy of `k`, so the join is an arena value; the call's branch stored the counted `k`
// itself. The function's return then found a counted result, made no independent copy of it, and
// could not tell whether the result borrows what `k` was built from: `k`, the argument's reference
// and everything behind them stayed with the function. Where the call's result is the very closure
// it named, the branch hands the join that closure's arena copy too, and the return copies the
// result and releases the owners behind the copy (GRC_NO_DECLINEDARGUMENTRETURNEDBYBRANCHCALL).
public sealed partial class Lowering
{
    private int ArenaCopyOfDeclinedArgumentReturnedByCall(Expr branch, Expr sibling, int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_DECLINEDARGUMENTRETURNEDBYBRANCHCALL") is not null
            || branch is not Expr.Call call
            || sibling is not Expr.Var siblingVariable
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _collectInferredTraitElaboration
            || _closureLabelFacts is null
            || ResolveTypeDeep(resultType) is not TypeRef.TFun function
            || HasFreeTypeVariables(function)
            || IsClosureTypeAdmitted(function)
            || !IsDeclinedCountedClosureOwner(siblingVariable.Name, function)
            || !IsCallOverCountedDeclinedClosure(call))
        {
            return resultTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        foreach (string name in FreeVars(call, new HashSet<string>(StringComparer.Ordinal)))
        {
            if (IsDeclinedCountedClosureOwner(name, function)
                && LookupOwnedValue(name) is { } owner
                && owner.FrameDepth == _lambdaDepth)
            {
                EmitArenaCopyWhereResultIsOwner(resultSlot, resultTemp, owner.Slot, function);
            }
        }

        int joinedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(joinedTemp, resultSlot));
        return joinedTemp;
    }

    private bool IsDeclinedCountedClosureOwner(string name, TypeRef.TFun function)
        => LookupOwnedValue(name) is { Type: { } type } owner
            && CanArenaCopyCapturedClosure(owner)
            && ResolveTypeDeep(type) is TypeRef.TFun ownerFunction
            && string.Equals(Pretty(ownerFunction), Pretty(function), StringComparison.Ordinal);

    private void EmitArenaCopyWhereResultIsOwner(int resultSlot, int resultTemp, int ownerSlot, TypeRef.TFun function)
    {
        string otherLabel = NewLabel("branch_call_result_other");
        int ownerTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownerTemp, ownerSlot));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, resultTemp, ownerTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(function), zeroTemp, resultTemp));
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, otherLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(otherLabel));
    }
}
