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
        if (!TryCollectSuccessorCells(successorTemp, parameterSlots, out cells, read, countedCallResults: true)
            || read.Count == 0
            || !read.All(noted.OldValues.ContainsKey))
        {
            return false;
        }

        parameterValues = [.. read.Select(slot => noted.OldValues[slot])];
        return true;
    }

    // An arm that hands on what a call returned counted (`match mk(i) with | Ls(js, _) -> (match st with
    // | Ls(_, g) -> Ls(js, g) | o -> o) | o -> o`, the last arm over mk's value). A counted successor is
    // retained and not copied, so nothing is released as its children: only the cells beside the arm
    // are. Taken for a cell another function built, it left the reference each of them took to a
    // child, `g` here, to nobody (GRC_NO_SUCCESSORCELLBESIDECALLARM).
    private bool IsCountedCallResultArm(int temp)
        => IsNotedFunctionTemp(_countedCallResults, temp);

    // The results of calls known to return a counted value, read again when the function's back edges
    // are written.
    private readonly Dictionary<object, HashSet<int>> _countedCallResults = NewFunctionTempNotes();

    private void NoteCountedCallResult(int resultTemp, bool counted)
    {
        if (counted && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCELLBESIDECALLARM") is null)
        {
            NoteFunctionTemp(_countedCallResults, resultTemp);
        }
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

    // The same arm over a name bound to a part of another value (`match mks(i) with | x :: _ -> (match
    // x with | Fn(s, _) -> (match st with | Fn(_, f) -> Fn(s, f) | ..) | o -> o)`, `o` an element of
    // the list a call returned): the value it was taken of is a word read out of a cell, where the
    // walk ends. The retain is of a counted value, which the back edge retains and does not copy, so
    // nothing is released as its children, as behind a call's counted result
    // (GRC_NO_SUCCESSORCELLBESIDEPARTARM).
    private bool IsRetainedPartArm(int temp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCELLBESIDEPARTARM") is not null
            || RetainedSuccessorArmSource(temp) is not int source)
        {
            return false;
        }

        HashSet<int> visited = [];
        while (visited.Add(source))
        {
            switch (DefinitionOf(source))
            {
                case IrInst.LoadMemOffset or IrInst.GetAdtField:
                    return true;
                case IrInst.Borrow borrow:
                    source = borrow.SourceTemp;
                    break;
                case IrInst.LoadLocal load when _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList() is [IrInst.StoreLocal only]:
                    source = only.Source;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }
}
