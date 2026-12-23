namespace Ashes.Semantics;

/// <summary>
/// A back edge that cannot reset the loop's arena still copies its counted successors out of it:
/// `loop(n - 1)(next :: seen)(last)`, with `next` a successor `let`'s arena cell, copies the cell
/// into the counted list with references of its own, and the cell, left in the arena, kept the
/// reference it was built with (`Full(s) -> Full(s)` retains `s`) for the rest of the program. The
/// release a resetting back edge makes of the cells of the `let`s it sits in is made here too, once
/// the successors are copied (GRC_NO_SUCCESSORLETCELLNORESET). Only when no successor can still
/// hold an arena cell of this iteration: each one is copied onto the counted heap, of a type no
/// cell fits in, or the loop parameter handed on as it is.
/// </summary>
public sealed partial class Lowering
{
    private static bool SuccessorLetCellNoResetReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETCELLNORESET") is null;

    private void EmitSuccessorLetCellReleasesWithoutReset(PendingTcoReset info, int[] normalizedTemps)
    {
        if (!SuccessorLetCellNoResetReleaseEnabled || info.SuccessorLetCells.Length == 0)
        {
            return;
        }

        for (int index = 0; index < info.ArgTypes.Length; index++)
        {
            bool copied = index < normalizedTemps.Length && normalizedTemps[index] >= 0;
            if (!copied && !CanArenaReset(Prune(info.ArgTypes[index])) && !info.PassThrough[index])
            {
                return;
            }
        }

        EmitSuccessorLetCellBackEdgeReleases(info);
    }

    // A back edge none of whose parameters is counted (`let w = (h, t) in loop(i + 1)(last)(sum +
    // size(w))`, `last` the same all along) gives the iteration's arena back, and with it the cells
    // of its `let`s, which kept their references. They are released once no successor reads the
    // iteration's values: at once when each is a number or a parameter handed on as it is, behind
    // the copies made of the others when those hold nothing of what they copied
    // (GRC_NO_SUCCESSORLETCELLARENARESET).
    private bool TryEmitSuccessorLetCellReleasesBeforeReset(PendingTcoReset info, bool successorsCopied)
    {
        if (info.SuccessorLetCells.Length == 0
            || info.CoroutineLoop
            || Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETCELLARENARESET") is not null
            || !Enumerable.Range(0, info.ArgTypes.Length).All(index =>
                info.PassThrough[index]
                || CanArenaReset(Prune(info.ArgTypes[index]))
                || (successorsCopied && IsCopiedWholeAtBackEdge(info, index))))
        {
            return false;
        }

        EmitSuccessorLetCellBackEdgeReleases(info);
        return true;
    }

    private bool IsCopiedWholeAtBackEdge(PendingTcoReset info, int index)
        => TcoBackEdgeArgCopyOutKind(info, index, out _, out _) != CopyOutKind.None
            && (Prune(info.ArgTypes[index]) is TypeRef.TStr
                || (TcoBackEdgeArgCopyOutKind(info, index, out _, out _) == CopyOutKind.DeepAdt && EmitDeepCopyIsComplete(info.ArgTypes[index])));
}
