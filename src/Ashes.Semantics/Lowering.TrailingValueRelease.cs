using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The value of the program's trailing expression. Nothing reads it, and it was returned from the
/// entry function as an ordinary function returns its result, for a caller that does not exist:
/// <c>"a" + Ashes.Text.fromInt(1)</c> as a program's last line left its text at exit, a list or a tree
/// all its cells. The value is released as the value of a <c>let</c> no one names is, at the end of the
/// entry: a binding read as the last line keeps the one reference its own scope releases, and a value
/// holding a resource closes it there (<c>GRC_NO_TRAILINGVALUERELEASE</c>). A program ending in an
/// effect (<c>Ashes.IO.print(x)</c>) answers <c>Unit</c>, which has no cell to release.
/// </summary>
public sealed partial class Lowering
{
    // Lowers the program's expression and releases its value. The type answered is the expression's
    // own; the result is a scalar once the value is released.
    private (int Temp, TypeRef Type) LowerProgramExpression(Expr expression)
    {
        int firstCurryStageArgumentOwner = BeginCurryStageArgumentOwners();
        (int Temp, TypeRef Type) result = LowerExpr(expression).AsPair();
        TypeRef type = Prune(result.Type);
        if (_collectInferredTraitElaboration
            || _diag.StructuredErrors.Count > 0
            || CanArenaReset(type)
            || type is TypeRef.TNamedType { Symbol.Name: "Unit" }
            || GetOwnedTypeName(type) is null
            || Environment.GetEnvironmentVariable("GRC_NO_TRAILINGVALUERELEASE") is not null)
        {
            ReleaseEntryGeneralRcOwnedSlots(result.Type);
            return result;
        }

        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, result.Temp));
        int exitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(exitTemp, 0));
        _arenaWatermarks.Push((-1, -1));
        PushOwnershipScope();
        TrackLetAndCurryStageArgumentOwnership(new Expr.Let("__trailing_value", expression, new Expr.IntLit(0)), slot, result, firstCurryStageArgumentOwner);
        PopOwnershipScope(new TypeRef.TInt(), exitTemp, suppressArenaReclaim: true);
        ReleaseEntryGeneralRcOwnedSlots(new TypeRef.TInt());
        return (exitTemp, result.Type);
    }
}
