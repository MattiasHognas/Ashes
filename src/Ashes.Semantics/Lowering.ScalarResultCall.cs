using Ashes.Frontend;

namespace Ashes.Semantics;

// Calls whose result holds nothing of their argument, and among them the calls whose result is a
// scalar: such a value holds nothing of the closure called either.
internal sealed class ResultIndependentCallSet : HashSet<IrInst>
{
    public ResultIndependentCallSet()
        : base(ReferenceEqualityComparer.Instance)
    {
    }

    public HashSet<IrInst> ScalarResults { get; } = new(ReferenceEqualityComparer.Instance);
}

public sealed partial class Lowering
{
    // A call returning a scalar (`Some(name) == None`, a trait method's Bool) was counted by lifetime
    // placement as an alias of every owner its closure or argument held, so an arena cell given to the
    // call escaped its owner's region through the stored Bool, and the cell's field store took a retain
    // released by nothing. A scalar holds no reference: the call's result is no alias of either
    // (GRC_NO_SCALARRESULTCALL).
    private TypeRef NoteScalarResultCall(int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SCALARRESULTCALL") is not null
            || !CanArenaReset(Prune(resultType))
            || Prune(resultType) is TypeRef.TNever)
        {
            return resultType;
        }

        for (int index = _inst.Count - 1; index >= 0; index--)
        {
            if (_inst[index] is IrInst.CallClosure call && call.Target == resultTemp)
            {
                _resultIndependentArgumentCalls.ScalarResults.Add(call);
                return resultType;
            }
        }

        return resultType;
    }
}

public sealed partial class Lowering
{
    // An equality's operands are borrowed by the comparison, whose Bool keeps nothing of them. An
    // operand built as an arena cell around a loop parameter (`Some(name) == found`, `name` a
    // parameter of the loop) retains the parameter for the cell, and only a call's argument frame
    // released such a retain behind the call: the operands are lowered in a frame of their own,
    // closed with the Bool result (GRC_NO_COMPARISONOPERANDRETAINS).
    private (int, TypeRef) LowerEqualityOp(Expr left, Expr right, bool negate)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COMPARISONOPERANDRETAINS") is not null)
        {
            return LowerEqualityOpCore(left, right, negate);
        }

        CallArgumentRetainFrame? outer = EnterCallArgumentRetainFrame();
        _ = BeginCallArgumentRetains(transfersChildren: true);
        (int, TypeRef)? result = null;
        try
        {
            result = LowerEqualityOpCore(left, right, negate);
            return result.Value;
        }
        finally
        {
            LeaveCallArgumentRetainFrame(outer, result);
        }
    }
}
