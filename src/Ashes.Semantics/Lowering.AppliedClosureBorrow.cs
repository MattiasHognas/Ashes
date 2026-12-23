using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The closure a call returns may be an arena closure reading the environment of the very closure
/// that was applied (`let g = pair(src) in one(g(2))`, `g`'s stage capturing what `g` captured), as
/// it may read a let owner passed as an argument. Released at the end of its let, `g` took its
/// captures with it, and the function's copy of the result read them freed. The applied closure is
/// borrowed like an argument is; outside a loop its own local is kept as an owned slot, released
/// behind the function's result where the result no longer reads it (GRC_NO_APPLIEDCLOSUREBORROW).
/// </summary>
public sealed partial class Lowering
{
    private static bool AppliedClosureBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDCLOSUREBORROW") is null;

    private void NoteCallClosureBorrows(Expr rootExpr, List<Expr> arguments, int resultTemp, TypeRef resultType)
    {
        _notingSelfCallArguments = IsOwnSelfCall(rootExpr, arguments.Count);
        NoteSelfCallResultType(resultType);
        NoteCallResultClosureBorrows(arguments, resultTemp, resultType);
        _notingSelfCallArguments = false;
        if (AppliedClosureBorrowEnabled
            && rootExpr is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, Type: { } type }
            && Prune(type) is TypeRef.TFun)
        {
            NoteCallResultClosureBorrows([variable], resultTemp, resultType);
        }
    }

    // The let owner of an applied closure as an owned slot of the function; false where it is kept
    // for the rest of the program instead.
    private bool TryKeepAppliedClosureInOwnedSlot(OwnershipInfo owner)
    {
        if (!AppliedClosureBorrowEnabled
            || !GeneralRcEnabled
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is not null
            || _lambdaDepth == 0
            || owner.FrameDepth != _lambdaDepth
            || owner is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, PerceusPatternOwner: false, PlacedPatternOwnerRelease: null, Type: { } type }
            || Prune(type) is not TypeRef.TFun
            || _generalRcOwnedSlots.Exists(owned => owned.Slot == owner.Slot))
        {
            return false;
        }

        RegisterGeneralRcOwnedSlot(owner.Slot, Prune(type));
        owner.ReleaseKind = ResourceReleaseKind.Moved;
        return true;
    }
}
