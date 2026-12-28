namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-bound arena cell whose constructor retains wait for a capturing closure
    // (`let context = Context(registry = registry, ..) in if i % 2 == 0 then drive(fresh(i))(f)(i - 1)
    // else drive(fresh(i))(given (k) -> nameOf(context))(i - 1)`) is captured only on the paths that
    // create the closure. A back edge no capturing closure can have run before (each is created in a
    // sibling arm, or is lowered after the edge) leaves a cell nothing reads again: the edge releases
    // the cell's retains as it does for a cell no closure captures at all
    // (GRC_NO_UNCAPTUREDEDGECELLRETAIN).
    private Dictionary<OwnershipInfo, (int Temp, TypeRef Type)[]> UncapturedArenaCellRetainsAtBackEdge(IReadOnlyList<OwnershipInfo> iterationOwnedDrops)
    {
        Dictionary<OwnershipInfo, (int Temp, TypeRef Type)[]> uncaptured = new(ReferenceEqualityComparer.Instance);
        if (!UncapturedEdgeCellRetainRuleEnabled)
        {
            return uncaptured;
        }

        foreach (OwnershipInfo owned in iterationOwnedDrops)
        {
            if ((IsArenaCellRetainOwner(owned) || IsParkedArenaCellRetainOwner(owned))
                && !owned.ArenaCellRetainsKeptForever
                && owned.PendingArenaCellCaptures == 0
                && (owned.ArenaCellRetains ?? owned.ParkedArenaCellRetains) is { Count: > 0 } retains
                && (owned.ArenaCellCapturingClosures is not { } closures
                    || closures.TrueForAll(closure => ReferenceEquals(closure.Body, _inst) && !ClosureCreationReachesEnd(closure.ClosureTemp))))
            {
                uncaptured[owned] = [.. retains];
            }
        }

        return uncaptured;
    }

    private static bool UncapturedEdgeCellRetainRuleEnabled
        => CapturedArenaCellRetainRuleEnabled
            && RuleSwitches.UNCAPTUREDEDGECELLRETAIN;

    // The capturing closures a back edge has to account for: those whose creation can have run
    // before it. One created in a sibling arm (a `match` with two closure arms) is another path's.
    private List<(string Label, int ClosureTemp, List<IrInst> Body)>? ArenaCellClosuresReachingBackEdge(OwnershipInfo owned)
        => owned.ArenaCellCapturingClosures is { } closures && UncapturedEdgeCellRetainRuleEnabled
            ? closures.FindAll(closure => !ReferenceEquals(closure.Body, _inst) || ClosureCreationReachesEnd(closure.ClosureTemp))
            : owned.ArenaCellCapturingClosures;

    private Dictionary<OwnershipInfo, List<(string Label, int ClosureTemp, List<IrInst> Body)>> ArenaCellClosuresAtBackEdge(IReadOnlyList<OwnershipInfo> iterationOwnedDrops)
    {
        Dictionary<OwnershipInfo, List<(string Label, int ClosureTemp, List<IrInst> Body)>> reaching = new(ReferenceEqualityComparer.Instance);
        if (!UncapturedEdgeCellRetainRuleEnabled)
        {
            return reaching;
        }

        foreach (OwnershipInfo owned in iterationOwnedDrops)
        {
            if (IsParkedArenaCellRetainOwner(owned) && ArenaCellClosuresReachingBackEdge(owned) is { } closures)
            {
                reaching[owned] = closures;
            }
        }

        return reaching;
    }

    // Whether control can run from a creation of the closure to the end of the body lowered so far.
    // A jump to a label not emitted yet leaves for code lowered after this point, which runs on
    // another path.
    private bool ClosureCreationReachesEnd(int closureTemp)
    {
        Dictionary<string, int> labels = new(StringComparer.Ordinal);
        Stack<int> pending = new();
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.Label label)
            {
                labels[label.Name] = index;
            }
            else if (StateMachineTransform.GetDefinedTemps(_inst[index]).Contains(closureTemp))
            {
                pending.Push(index);
            }
        }

        bool[] seen = new bool[_inst.Count];
        while (pending.Count > 0)
        {
            int index = pending.Pop();
            if (index >= _inst.Count)
            {
                return true;
            }

            if (seen[index])
            {
                continue;
            }

            seen[index] = true;
            foreach (int next in FlowSuccessors(index, labels))
            {
                pending.Push(next);
            }
        }

        return false;
    }

    private IEnumerable<int> FlowSuccessors(int index, Dictionary<string, int> labels)
    {
        switch (_inst[index])
        {
            case IrInst.Jump jump:
                if (labels.TryGetValue(jump.Target, out int target))
                {
                    yield return target;
                }

                break;
            case IrInst.JumpIfFalse branch:
                yield return index + 1;
                if (labels.TryGetValue(branch.Target, out int falseTarget))
                {
                    yield return falseTarget;
                }

                break;
            case IrInst.SwitchTag switchTag:
                foreach ((long _, string caseLabel) in switchTag.Cases)
                {
                    if (labels.TryGetValue(caseLabel, out int caseTarget))
                    {
                        yield return caseTarget;
                    }
                }

                if (labels.TryGetValue(switchTag.DefaultLabel, out int defaultTarget))
                {
                    yield return defaultTarget;
                }

                break;
            case IrInst.Return:
            case IrInst.TcoResetPending:
                break;
            default:
                yield return index + 1;
                break;
        }
    }

    // At the back edge: the retains of a cell the edge's path never captured. Those of a parked owner
    // are noted for the release of the cell that follows on the same edge, which leaves those
    // children out as it does after the release behind settled closures (`let q = Run(go = st.go, ..)
    // in if i % 2 == 1 then loop(i + 1)(n)(st) else let recursive inner j a = .. q .. in ..`): released
    // again there, the state lost the references it still holds
    // (GRC_NO_UNCAPTUREDPARKEDRETAINSRELEASEDBEFORECELL).
    private bool EmitUncapturedArenaCellRetainReleases(PendingTcoReset info, OwnershipInfo owned)
    {
        if (!info.ArenaCellEdgeCaptures.UncapturedRetains.TryGetValue(owned, out (int Temp, TypeRef Type)[]? retains))
        {
            return false;
        }

        if (RuleSwitches.UNCAPTUREDPARKEDRETAINSRELEASEDBEFORECELL && IsParkedArenaCellRetainOwner(owned))
        {
            NoteParkedCellRetainsReleased(info, [.. retains]);
        }

        EmitRealRetainReleases([.. retains], "let_arena_cell_retain_absent");
        return true;
    }
}

public sealed partial class Lowering
{
    // What one back edge knows of the iteration's captured arena cells: the retains of the cells no
    // closure of its path captured, and for the others the capturing closures its path can have created.
    private sealed record ArenaCellEdgeCaptures(
        Dictionary<OwnershipInfo, (int Temp, TypeRef Type)[]> UncapturedRetains,
        Dictionary<OwnershipInfo, List<(string Label, int ClosureTemp, List<IrInst> Body)>> Closures)
    {
        // The capturing closures settled at this back edge's tail call (NoteCellClosureSettledInBody).
        public HashSet<(List<IrInst> Body, int ClosureTemp)> Settled { get; init; } = [];

        // The capturing closures stored into successor closures of this back edge, with those hosts
        // (NoteHostedCellClosure); each is settled only once its hosts are copied on this edge.
        public Dictionary<(List<IrInst> Body, int ClosureTemp), int[]> Hosted { get; init; } = [];

        public static ArenaCellEdgeCaptures None { get; } = new(
            new(ReferenceEqualityComparer.Instance),
            new(ReferenceEqualityComparer.Instance));
    }
}
