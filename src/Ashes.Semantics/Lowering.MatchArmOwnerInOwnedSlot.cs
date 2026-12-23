namespace Ashes.Semantics;

// The value an arm matched, kept because an arena closure of the arm's result may read it (`match
// both(..)(..) with | (l, r) -> append(l)(r)`, lists of closures), was kept for the rest of the
// program, though the function's result is often a counted copy holding references of its own. Its
// local is kept as an owned slot of the function instead, as an applied closure's is: released
// behind the function's result where that no longer reads the value, and kept where it may. A loop
// keeps it as before: a later iteration stores its own value there
// (GRC_NO_MATCHARMOWNERINOWNEDSLOT).
public sealed partial class Lowering
{
    private static bool MatchArmOwnerInOwnedSlotEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_MATCHARMOWNERINOWNEDSLOT") is null;

    // Set while the owners of a match arm's scope are being kept at its exit.
    private bool _keepingMatchArmOwners;

    private void KeepMatchArmOwner(string name, (int Temp, TypeRef Type) result)
    {
        _keepingMatchArmOwners = true;
        _matchArmResultTemp = result.Temp;
        KeepOwnerBorrowedByEscapingArenaClosure(name, result);
        _keepingMatchArmOwners = false;
    }

    // In the program entry the kept value is a top-level one (`let kept = match pair with | (x, y) ->
    // given (u) -> x(u) + y(u)`): its owned slot is released at the program's exit, behind every read
    // of the closure over it (GRC_NO_ENTRYMATCHOWNERINOWNEDSLOT).
    private bool IsProgramEntryMatchOwnerKept()
        => Environment.GetEnvironmentVariable("GRC_NO_ENTRYMATCHOWNERINOWNEDSLOT") is null
            && _activeFunctionOrigin is { Kind: IrFunctionOriginKind.ProgramEntry };

    private bool TryKeepMatchArmOwnerInOwnedSlot(OwnershipInfo owner)
    {
        bool inLoop = (_tcoCtx ?? _generalRcBackEdgeLoop) is not null && !MatchArmLeavesLoop();
        if (!_keepingMatchArmOwners
            || !MatchArmOwnerInOwnedSlotEnabled
            || (inLoop && !MatchArmStaysInItsRound())
            || (_lambdaDepth == 0 && !IsProgramEntryMatchOwnerKept())
            || _inCoroutineBody
            || owner.FrameDepth != _lambdaDepth
            || owner is not
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                PerceusPatternOwner: false,
                PlacedPatternOwnerRelease: null,
                ArenaCellRetains: null,
                ParkedArenaCellRetains: null,
                Type: { } type,
            }
            || ContainsUnresolvedLayoutType(type, [])
            || Prune(type) is not (TypeRef.TTuple or TypeRef.TList or TypeRef.TNamedType)
            || _generalRcOwnedSlots.Exists(owned => owned.Slot == owner.Slot))
        {
            return false;
        }

        if (inLoop)
        {
            KeepAppliedClosureForTheIteration(owner.Slot, Prune(type), _matchArmResultTemp);
        }
        else
        {
            RegisterGeneralRcOwnedSlot(owner.Slot, Prune(type));
        }

        owner.ReleaseKind = ResourceReleaseKind.Moved;
        return true;
    }
}
