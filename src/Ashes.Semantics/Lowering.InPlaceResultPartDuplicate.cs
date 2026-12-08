namespace Ashes.Semantics;

// A loop's arena result holding a part duplicate (`then Some(bindingName)`, the name matched out of
// the list parameter) beside other owned values the result does not reach (resolved types compared
// on the way) is kept in place, uncopied, when the part duplicate's slot is withdrawn: nothing then
// copies the result and nothing releases the duplicate the arena constructor holds. The slot stays
// registered, so the result reaches an owned value and is copied into the arena with the slots
// released behind the copy, as a result reaching only its part duplicate is.
public sealed partial class Lowering
{
    private static bool InPlaceResultPartDuplicateEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INPLACERESULTPARTDUP") is null;

    private bool KeepsResultInPlaceWithoutPartDuplicates(int bodyTemp, TypeRef resultType)
    {
        if (!InPlaceResultPartDuplicateEnabled || !UnreachedResultInPlaceRuleEnabled || IsRuntimeManagedResultTemp(bodyTemp))
        {
            return false;
        }

        TypeRef pruned = Prune(resultType);
        if (CanArenaReset(pruned) || ContainsUnresolvedLayoutType(pruned, []))
        {
            return false;
        }

        List<GeneralRcOwnedSlot> others = [.. _generalRcOwnedSlots.Where(owned => !owned.PartDuplicate)];
        return GetCallCopyOutKind(pruned, out _, out _) is not (CopyOutKind.Shallow or CopyOutKind.List or CopyOutKind.DeepAdt)
            && OwnedSlotsOutOfResultReach(bodyTemp, pruned, others).Count == others.Count;
    }
}
