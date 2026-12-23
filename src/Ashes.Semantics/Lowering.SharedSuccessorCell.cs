namespace Ashes.Semantics;

// One arena cell handed to a back edge as two successors (`loop(n - 1)(next)(next)`, or a name and
// a join that carries the same cell) is copied once per successor, and each copy of a named
// successor released the references the cell's children hold: one release too many per child. The
// release of a later successor is skipped when its source is the very cell an earlier successor of
// the same back edge was copied from (GRC_NO_SHAREDSUCCESSORCELL).
public sealed partial class Lowering
{
    private static bool SharedSuccessorCellRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SHAREDSUCCESSORCELL") is null;

    // The sources of the successors this back edge copied before the one being copied.
    private List<int>? _earlierSuccessorSources;

    private void NoteEarlierSuccessorSources(PendingTcoReset info, int index)
    {
        _earlierSuccessorSources = null;
        NoteParameterValuesBesideSuccessor(info, index);
        if (!SharedSuccessorCellRuleEnabled)
        {
            return;
        }

        List<int> earlier = [];
        for (int other = 0; other < index; other++)
        {
            if (Prune(info.ArgTypes[other]) is TypeRef.TNamedType or TypeRef.TTuple
                && info.ParamPlacements[other]?.Representation == TcoPlacementRepresentation.RuntimeRc
                && !info.PassThrough[other])
            {
                earlier.Add(info.ArgTemps[other]);
            }
        }

        _earlierSuccessorSources = earlier.Count > 0 ? earlier : null;
    }

    // The label a named successor's release of its source's children jumps to when an earlier
    // successor was copied from the same cell; null when there is nothing to compare.
    private string? BeginSharedSuccessorCellGuard(int sourceTemp, bool namedSuccessor)
    {
        List<int> earlier = _earlierSuccessorSources ?? [];
        if (namedSuccessor
            && _successorCopyParameterSlots is { } parameterSlots
            && TryCollectCellsBesideParameterArms(sourceTemp, parameterSlots, out _, out List<int> parameterValues))
        {
            // The value may be the parameter's own, whose children are not the cell's to release.
            earlier = [.. earlier, .. parameterValues];
        }

        if (!namedSuccessor || earlier.Count == 0)
        {
            return null;
        }

        string skipLabel = NewLabel("rc_source_cell_shared");
        foreach (int other in earlier)
        {
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, sourceTemp, other));
            Emit(new IrInst.JumpIfFalse(differsTemp, skipLabel));
        }

        return skipLabel;
    }

    private void EndSharedSuccessorCellGuard(string? skipLabel)
    {
        if (skipLabel is not null)
        {
            Emit(new IrInst.Label(skipLabel));
        }
    }
}
