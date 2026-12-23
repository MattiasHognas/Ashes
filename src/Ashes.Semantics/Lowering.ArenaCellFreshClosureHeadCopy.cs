using Ashes.Frontend;

namespace Ashes.Semantics;

// A list cell holding a closure of a function type the closure data gate declines stays in the
// arena, and an arena cell releases nothing it holds. A counted closure a call produced right there
// (`stage(["a"]) :: acc` or `[renderer(cases)(env)]`, the call returning a closure on the counted
// heap) had the cell as its only holder: the closure, its environment and every counted value it
// captured leaked once per cell. The cell now stores the closure's arena copy, running the twin of
// its label (Lowering.ArenaClosureTwin.cs), and the counted closure is released at once, as an arena
// tuple's fresh closure is. A closure whose label has no copy is stored as before
// (GRC_NO_ARENACELLFRESHCLOSUREHEAD).
public sealed partial class Lowering
{
    private static bool ArenaCellFreshClosureHeadCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACELLFRESHCLOSUREHEAD") is null;

    private static bool ArenaCellClosureCopyDemotedEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACELLCLOSURECOPYDEMOTED") is null;

    private LoweredValue CopyFreshClosureHeadIntoArenaCell(Expr cell, Expr source, LoweredValue head, LoweredValueRequest request, bool lateDuplicate)
    {
        if (lateDuplicate
            || !ArenaCellFreshClosureHeadCopyEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || _closureLabelFacts is null
            || IsBackEdgeCopiedCell(cell)
            || (request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
                && IsRuntimeManageableListElement(head.Type, head.Temp)))
        {
            return head;
        }

        if (IsDeclinedFreshClosureElement(head) is not { } function)
        {
            KeepNamedClosureBehindArenaHolder(source, head);
            return SettleInlineClosureHandOver(source, head);
        }

        return CreateLoweredValue(EmitFreshClosureArenaCopy(head.Temp, function, demoted: ArenaCellClosureCopyDemotedEnabled), head.Type);
    }
}
