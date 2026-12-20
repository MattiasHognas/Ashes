namespace Ashes.Semantics;

// A loop's owned slot holding a fresh call result handed to a call whose closure result escapes
// (`collect(n - 1)(renderer(makeCases(n))(env) :: acc)`) is copied like a function's owned slot:
// the closure reads an arena copy, the counted value is released and the slot cleared before the
// call. The slot's later readers all find it empty: the predecessor the next iteration saves from
// it before storing again, the back-edge and loop-exit releases, which skip an empty slot. Taken
// only for a copy proven complete, since the release behind it frees whatever the copy still names
// (GRC_NO_LOOPSLOTCLOSURERESULTARGUMENTCOPY).
public sealed partial class Lowering
{
    private static bool LoopSlotClosureResultArgumentCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPSLOTCLOSURERESULTARGUMENTCOPY") is null;

    private bool LoopSlotArgumentCopyAdmitted(GeneralRcOwnedSlot owned)
        => LoopSlotClosureResultArgumentCopyEnabled
            && !owned.HandedOverParts
            && !owned.PartDuplicate
            && owned.AliasTemp < 0
            && (CopiedBySynthesizedListCopier(Prune(owned.Type))
                ? ArenaCopySharesNothingValue(owned.Type)
                : EmitDeepCopyIsComplete(owned.Type));

    // A list whose heads the plain deep copy does not reach goes through the synthesized list
    // copier (EmitSharesNothingArenaCopy); everything else through the deep copy itself.
    private bool CopiedBySynthesizedListCopier(TypeRef type)
        => type is TypeRef.TList && !IsDeepCopyOutSafeType(type);

    private int EmitLoopSlotArgumentCopy(int argumentTemp, TypeRef type)
        => CopiedBySynthesizedListCopier(type)
            ? EmitSharesNothingArenaCopy(argumentTemp, type)
            : EmitDeepCopyBehindRelease(argumentTemp, type);
}
