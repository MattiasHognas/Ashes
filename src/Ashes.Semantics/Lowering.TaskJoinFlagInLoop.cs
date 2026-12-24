namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool TaskJoinFlagInLoopEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TASKJOINFLAGINLOOP") is null;

    // Where the flag of a task result's join is cleared. An async body without an await is lowered in
    // the function around it. At the start of a loop's function the clearing moved the place, in
    // front of the loop's label, where the parameters are put onto the counted heap: the copy read a
    // parameter's local before the parameter was stored in it, and the loop never ended or ran on
    // garbage (`let t = async (if i % 2 == 0 then s else h) in loop(i + 1)(n)(Fn(done(t), ..))`).
    // It is cleared at the start of each round instead, which also forgets the round before
    // (GRC_NO_TASKJOINFLAGINLOOP).
    private int TaskJoinFlagClearingIndex()
        => TaskJoinFlagInLoopEnabled && _tcoCtx is { BodyLabel: { } bodyLabel }
            ? _inst.FindIndex(instruction => instruction is IrInst.Label label && string.Equals(label.Name, bodyLabel, StringComparison.Ordinal))
            : -1;

    // An arm answering a name matched out of the loop's parameter stores the duplicate taken for it,
    // a marker until the loop's end decides whether it is a retain. The flag is raised then, for the
    // copy of the task's result to release what the marker became.
    private readonly List<(List<IrInst> Body, int FlagTemp, int DuplicateTemp)> _taskJoinFlagsOfMarkers = [];

    private void NoteTaskJoinFlagOfMarker(int flagTemp, int storedTemp)
    {
        if (TaskJoinFlagInLoopEnabled && _tcoCtx is not null && DefinitionOf(storedTemp) is IrInst.RcDup { RuntimeManaged: false })
        {
            _taskJoinFlagsOfMarkers.Add((_inst, flagTemp, storedTemp));
        }
    }

    private void RaiseTaskJoinFlagsOfRetains()
    {
        foreach ((List<IrInst> body, int flagTemp, int duplicateTemp) in _taskJoinFlagsOfMarkers)
        {
            if (ReferenceEquals(body, _inst)
                && DefinitionOf(duplicateTemp) is IrInst.RcDup { RuntimeManaged: true }
                && _inst.FindIndex(instruction => instruction is IrInst.LoadConstInt flag && flag.Target == flagTemp) is int index and >= 0)
            {
                _inst[index] = ((IrInst.LoadConstInt)_inst[index]) with { Value = 1 };
            }
        }

        _ = _taskJoinFlagsOfMarkers.RemoveAll(noted => ReferenceEquals(noted.Body, _inst));
    }
}
