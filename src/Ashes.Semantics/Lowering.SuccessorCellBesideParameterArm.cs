namespace Ashes.Semantics;

/// <summary>
/// A successor handed on by name whose value is a join of the loop's own parameter and a cell the
/// round built (<c>let r = if c then st else match mk(i) with | Some(p) -> Some(p) | None -> None
/// in pong(i + 1)(n)(r)</c>). The cell was built as a successor of a parameter still in the arena,
/// so it holds a reference of its own to each child; the parameter then went onto the counted
/// heap, and the back edge's copy of the cell left those references where they were, since a
/// parameter reaching the successor made the cell look like one another function built: one child
/// a round. Seen in a mutually recursive group, whose parameters are placed at the first back
/// edge. The parameter's read is no cell: the children of the cells beside it are released as
/// those of a successor without such an arm are, behind a test that the value copied is not the
/// parameter's own (<c>GRC_NO_SUCCESSORCELLBESIDEPARAMETERARM</c>).
/// </summary>
public sealed partial class Lowering
{
    // For the successor being copied: the values its loop's parameters held before the back edge
    // stored over them, by slot.
    private (List<IrInst> Body, int Successor, Dictionary<int, int> OldValues)? _parameterValuesBesideSuccessor;

    private void NoteParameterValuesBesideSuccessor(PendingTcoReset info, int index)
    {
        _parameterValuesBesideSuccessor = null;
        if (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCELLBESIDEPARAMETERARM") is not null)
        {
            return;
        }

        Dictionary<int, int> oldValues = [];
        for (int other = 0; other < info.ParamSlots.Length && other < info.OldRuntimeParamTemps.Length; other++)
        {
            if (info.OldRuntimeParamTemps[other] >= 0)
            {
                oldValues[info.ParamSlots[other]] = info.OldRuntimeParamTemps[other];
            }
        }

        _parameterValuesBesideSuccessor = (_inst, info.ArgTemps[index], oldValues);
    }

    // The cells reaching the successor when the only other values reaching it are reads of
    // parameters whose old values are known, and those values.
    private bool TryCollectCellsBesideParameterArms(int successorTemp, HashSet<int> parameterSlots, out List<int> cells, out List<int> parameterValues)
    {
        cells = [];
        parameterValues = [];
        if (_parameterValuesBesideSuccessor is not { } noted
            || !ReferenceEquals(noted.Body, _inst)
            || noted.Successor != successorTemp)
        {
            return false;
        }

        HashSet<int> read = [];
        if (!TryCollectSuccessorCells(successorTemp, parameterSlots, out cells, read)
            || read.Count == 0
            || !read.All(noted.OldValues.ContainsKey))
        {
            return false;
        }

        parameterValues = [.. read.Select(slot => noted.OldValues[slot])];
        return true;
    }

    // An arm that hands on a value a pattern bound (`match st with | Ls(_, g) -> Ls(js, g) | o ->
    // o`) retains it for the join: the retain is the value it was taken of, and the walk over the
    // values reaching the successor goes on there. Taken for a value of another function, it left
    // every child of the cells beside it unreleased (GRC_NO_SUCCESSORCELLBESIDERETAINEDARM).
    private int? RetainedSuccessorArmSource(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCELLBESIDERETAINEDARM") is null
            && FindLastInstruction(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } retain && retain.Target == temp) is int index and >= 0
                ? ((IrInst.RcDup)_inst[index]).SourceTemp
                : null;
}
