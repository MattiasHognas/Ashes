using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A curry stage argument no let of the function took as its owner (the stage call sits in a
/// tuple or a call argument, `pick(k)((emitAdd("z")(rtOf(x)), 0))`) kept its counted call result
/// unowned for good. The function itself owns it: once the body's result is computed, the slot is
/// released, when the function is no loop (its slot is written at most once per call and starts
/// at zero), and the result can neither hold the stage's arena closure nor view the argument: a
/// scalar, or a newly produced string (GRC_NO_FUNCTIONCURRYSTAGEARGUMENTOWNER).
/// </summary>
public sealed partial class Lowering
{
    private static bool FunctionCurryStageArgumentOwnerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FUNCTIONCURRYSTAGEARGUMENTOWNER") is null;

    private void ReleaseFunctionCurryStageArgumentOwners(Expr.Lambda lambda, int bodyTemp, TypeRef bodyType)
    {
        List<CurryStageArgumentOwner> owners = _curryStageArgumentOwners.FindAll(IsCurryStageArgumentOwnerOfThisFrame);
        if (owners.Count == 0)
        {
            return;
        }

        _curryStageArgumentOwners.RemoveAll(IsCurryStageArgumentOwnerOfThisFrame);
        if (!FunctionCurryStageArgumentOwnerEnabled
            || !GeneralRcEnabled
            || lambda.Body is Expr.Lambda
            || _tcoCtx is not null
            || _inCoroutineBody
            || _inliningInProgress.Count > 0
            || !ResultLeavesCurryStageArgumentsUnread(bodyTemp, bodyType))
        {
            return;
        }

        foreach (CurryStageArgumentOwner owner in owners)
        {
            if (GetOwnedTypeName(owner.Type) is { } typeName)
            {
                EmitGuardedPlacedRelease(owner.Slot, typeName);
            }
        }
    }

    private bool ResultLeavesCurryStageArgumentsUnread(int bodyTemp, TypeRef bodyType)
        => Prune(bodyType) switch
        {
            TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune => true,
            TypeRef.TStr => _tempOwnershipFacts.TryGetValue(bodyTemp, out LoweredTempOwnershipFact? fact)
                && fact is { Representation: LoweredTempRepresentation.RuntimeRc, Ownership: LoweredTempOwnershipKind.NewlyProduced },
            _ => false,
        };

    // The slot holds the counted argument on the paths that stored it and zero on the others.
    private void EmitGuardedPlacedRelease(int slot, string typeName)
    {
        int value = NewTemp();
        Emit(new IrInst.LoadLocal(value, slot));
        int zero = NewTemp();
        Emit(new IrInst.LoadConstInt(zero, 0));
        int present = NewTemp();
        Emit(new IrInst.CmpIntNe(present, value, zero));
        string absent = NewLabel("curry_stage_argument_absent");
        Emit(new IrInst.JumpIfFalse(present, absent));
        int counted = NewTemp();
        Emit(new IrInst.IsReferenceCounted(counted, value));
        Emit(new IrInst.JumpIfFalse(counted, absent));
        Emit(new IrInst.RcDrop(value, typeName, -1, true));
        Emit(new IrInst.StoreLocal(slot, zero));
        Emit(new IrInst.Label(absent));
    }
}
