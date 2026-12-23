using Ashes.Frontend;

namespace Ashes.Semantics;

// An arm that is a call building its closure over the matched parts (`| x :: rest -> mkc(x)(rest)`)
// was handed arena copies of the parts, since the match releases them behind the call's arena
// closure. When the callee is known and its closure's environment is owned when copied, the call is
// handed the parts as they are and its closure copied onto the counted heap at once: the copy takes a
// reference of each counted part, whatever its size, and is kept as an arm's own counted closure is
// (GRC_NO_RUNTIMECOUNTEDARMCALLS).
public sealed partial class Lowering
{
    private static bool RunTimeCountedArmCallsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RUNTIMECOUNTEDARMCALLS") is null;

    private readonly Dictionary<Expr.Call, RunTimeCountedArms> _runTimeCountedArmCalls = new(ReferenceEqualityComparer.Instance);

    // The call whose result is copied as soon as it returns.
    private Expr.Call? _resultCopiedAtOnceCall;

    // An argument of such a call is passed as it is, and the call's result borrows it no longer than
    // the copy takes.
    private bool PassesArgumentOfCopiedResultCall(Expr.Call call, Expr argument)
    {
        if (!ReferenceEquals(call, _resultCopiedAtOnceCall))
        {
            return false;
        }

        _arenaCopiedClosureArguments.Add(argument);
        return true;
    }

    private bool ReturnsClosureOwnedWhenCopied(Expr.Call call)
    {
        List<Expr> arguments = [];
        Expr root = CollectCallArgs(call, arguments);
        if (!arguments.TrueForAll(argument => argument is Expr.Var) || !TryResolveKnownFunctionLabel(root, out string label))
        {
            return false;
        }

        foreach (Expr _ in arguments)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? returned))
            {
                return false;
            }

            label = returned;
        }

        return IsEnvironmentOwnedWhenCopiedLabel(label);
    }

    private (int Temp, TypeRef Type) LowerCallOrRunTimeCountedArmCall(Expr.Call call, LoweredValueRequest request)
    {
        if (ResourceArgumentLet(call) is { } boundArgument)
        {
            return LowerLet(boundArgument, request);
        }

        if (!_runTimeCountedArmCalls.Remove(call, out RunTimeCountedArms? arms) || !ReturnsClosureOwnedWhenCopied(call))
        {
            return LowerCall(call, request);
        }

        int resultSlot = NewLocal();
        string arenaLabel = NewLabel("arm_call_arena");
        string doneLabel = NewLabel("arm_call_done");
        int start = _inst.Count;
        Expr.Call? outerCall = _resultCopiedAtOnceCall;
        _resultCopiedAtOnceCall = call;
        int firstOwnedSlot = _generalRcOwnedSlots.Count;
        (int callTemp, TypeRef type) = LowerCall(call, request);
        _resultCopiedAtOnceCall = outerCall;
        if (arms.OnlyWhenRequested && !IsReturnedAlwaysCounted(type))
        {
            InsertEmitted(start, () => EmitJumpUnlessTuplePartsRequested(arenaLabel));
        }

        // A closure the callee made counted already is owned as any call's is.
        Emit(new IrInst.StoreLocal(resultSlot, callTemp));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, callTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copiesTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(copiesTemp, countedTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiesTemp, doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, callTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.StoreLocal(arms.OwnedSlot, copyTemp));
        // The copy holds references of its own, so what the call kept for its arena closure goes.
        EmitGeneralRcOwnedSlotDrops([.. _generalRcOwnedSlots.Skip(firstOwnedSlot).Where(owned => !owned.Predecessor)]);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        (int arenaTemp, TypeRef arenaType) = LowerCall(call, request);
        Unify(type, arenaType);
        Emit(new IrInst.StoreLocal(resultSlot, arenaTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return (resultTemp, type);
    }
}
