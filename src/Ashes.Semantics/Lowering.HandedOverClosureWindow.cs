using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The arena window of a call whose closure result the callee hands over at run time (`let prev =
/// deep(n - 1)` inside `deep`, whose own result is not yet known to be counted). The caller owns
/// the counted closure, whose type is admitted to reference-counted data, so it owns all it
/// captured; what the callee left in the arena (the captures its closure was copied from) stayed
/// there until the caller returned, a second copy of every level's captures. The window is given
/// back on the path where the closure was handed over (GRC_NO_HANDEDOVERCLOSUREWINDOW).
/// </summary>
public sealed partial class Lowering
{
    // Only a call whose arguments are scalars computed without a call: nothing the caller made in
    // the window, and no owned slot of it, is read afterwards.
    private void GiveBackWindowOfHandedOverClosure(List<Expr> arguments, TypeRef resultType, bool windowKept, int cursorSlot, int endSlot)
    {
        if (!windowKept
            || _keptCallResultSlot < 0
            || _inCoroutineBody
            || !GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_HANDEDOVERCLOSUREWINDOW") is not null
            || Prune(resultType) is not TypeRef.TFun function
            || ContainsUnresolvedLayoutType(function, [])
            || !IsClosureDataAdmissible(function)
            || !arguments.TrueForAll(IsScalarWithoutCall))
        {
            return;
        }

        string keptLabel = NewLabel("closure_window_kept");
        int handedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(handedTemp, _keptCallResultSlot));
        EmitSkipUnlessPresent(handedTemp, keptLabel);
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, handedTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, keptLabel));
        int preRestoreEndSlot = NewLocal();
        EmitPostGuardedArenaRestore(cursorSlot, endSlot, preRestoreEndSlot);
        EmitPostGuardedArenaReclaim(endSlot, preRestoreEndSlot);
        Emit(new IrInst.Label(keptLabel));
    }

    private bool IsScalarWithoutCall(Expr argument)
        => argument switch
        {
            Expr.IntLit or Expr.BoolLit => true,
            Expr.Var variable => Lookup(variable.Name) is Binding.Local local && CanArenaReset(Prune(local.Type)),
            Expr.Add sum => IsScalarWithoutCall(sum.Left) && IsScalarWithoutCall(sum.Right),
            Expr.Subtract difference => IsScalarWithoutCall(difference.Left) && IsScalarWithoutCall(difference.Right),
            _ => false,
        };
}
