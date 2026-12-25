namespace Ashes.Semantics;

/// <summary>
/// Which of a coroutine body's owned temps are still theirs at an await. The temps saved at an await
/// are those defined ahead of it and used behind it in the instruction list, whatever the path: a
/// text one arm released before its await and the other arm reads
/// (<c>if c then (.. await ..) else go(s + t)</c>) was saved in the first arm too, and the frame's
/// dropper released it a second time. An owned temp no path from the await uses is not saved there
/// (GRC_NO_FLOWLIVEOWNEDTEMPS).
/// </summary>
internal static class StateMachineOwnedTemps
{
    public static void RemoveDeadAtAwaits(List<IrInst> instructions, List<int> awaitPositions, List<HashSet<int>> liveAcross)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_FLOWLIVEOWNEDTEMPS") is not null)
        {
            return;
        }

        HashSet<int> owned = [.. instructions
            .OfType<IrInst.RcDrop>()
            .Where(release => release is { RuntimeManaged: true, OwnerSlot: >= 0 })
            .Select(release => release.SourceTemp)];
        if (owned.Count == 0)
        {
            return;
        }

        List<IrCfgBlock> blocks = [.. IrControlFlowGraph.Build(instructions)];
        for (int index = 0; index < awaitPositions.Count; index++)
        {
            int position = awaitPositions[index];
            _ = liveAcross[index].RemoveWhere(temp => owned.Contains(temp) && !IsUsedBehind(instructions, blocks, position, temp));
        }
    }

    private static bool IsUsedBehind(List<IrInst> instructions, List<IrCfgBlock> blocks, int position, int temp)
    {
        HashSet<int> seen = [];
        Stack<(int Block, int Start)> pending = new();
        pending.Push((blocks.FindIndex(block => position >= block.Start && position < block.End), position + 1));
        while (pending.Count > 0)
        {
            (int blockIndex, int start) = pending.Pop();
            IrCfgBlock block = blocks[blockIndex];
            bool redefined = false;
            for (int index = start; index < block.End && !redefined; index++)
            {
                if (StateMachineTransform.GetUsedTemps(instructions[index]).Contains(temp))
                {
                    return true;
                }

                redefined = StateMachineTransform.GetDefinedTemps(instructions[index]).Contains(temp);
            }

            if (redefined)
            {
                continue;
            }

            foreach (int successor in block.Successors.Where(seen.Add))
            {
                pending.Push((successor, blocks[successor].Start));
            }
        }

        return false;
    }
}
