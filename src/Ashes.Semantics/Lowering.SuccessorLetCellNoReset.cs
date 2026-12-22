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
}
