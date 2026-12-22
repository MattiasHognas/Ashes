namespace Ashes.Semantics;

// The uses of a closure over a let-bound arena cell that a back edge has to account for are those on
// its own path. An earlier back edge of the body (its reset is still a placeholder that ends the
// path), or an arm that leaves for a label lowered after the tail call, runs in another iteration
// than the one reaching this edge: `if i % 2 == 0 then drive(..)(g)(i - 1) else drive(..)(g)(i - 1)`
// stores g into the parameter slot on both edges, and the other edge's store, followed by this
// edge's read of the old parameter, made the closure look read after its successor store
// (GRC_NO_EDGEPATHCELLCLOSURE).
public sealed partial class Lowering
{
    private static bool EdgePathCellClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EDGEPATHCELLCLOSURE") is null;

    private (List<IrInst> Body, int Count, bool[] OnPath)? _edgePathCache;

    // Whether control can run from the instruction to the end of the body lowered so far.
    private bool OnCurrentEdgePath(int index)
    {
        if (!EdgePathCellClosureRuleEnabled)
        {
            return true;
        }

        if (_edgePathCache is not { } cache || !ReferenceEquals(cache.Body, _inst) || cache.Count != _inst.Count)
        {
            cache = (_inst, _inst.Count, InstructionsReachingEnd());
            _edgePathCache = cache;
        }

        return index < 0 || index >= cache.OnPath.Length || cache.OnPath[index];
    }

    private bool[] InstructionsReachingEnd()
    {
        Dictionary<string, int> labels = new(StringComparer.Ordinal);
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.Label label)
            {
                labels[label.Name] = index;
            }
        }

        bool[] onPath = new bool[_inst.Count];
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int index = _inst.Count - 1; index >= 0; index--)
            {
                if (!onPath[index] && FlowSuccessors(index, labels).Any(next => next >= _inst.Count || onPath[next]))
                {
                    onPath[index] = true;
                    changed = true;
                }
            }
        }

        return onPath;
    }
}
