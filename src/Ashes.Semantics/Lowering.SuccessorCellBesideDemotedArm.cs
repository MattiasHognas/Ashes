namespace Ashes.Semantics;

/// <summary>
/// A successor that joins a cell the round built with a counted value the arm owns and hands on
/// as it is (<c>pong(i + 1)(n)(match x with | Name(s) -> Name(s) | o -> o)</c>), for a parameter
/// still in the arena when the join is lowered: the counted arm is copied into the arena and its
/// reference released (DemoteArenaSuccessorJoinArms), and the cell takes a reference to each
/// child. The parameter of a mutually recursive group then goes onto the counted heap, and the
/// back edge's copy of the cell kept those references, since the arena copy reaching the
/// successor is no cell and made the successor look like one another function built: one child a
/// round. The arena copy holds no reference: it is a complete copy whose children are in the
/// arena, the counted value itself when the copy is not complete (the back edge retains that and
/// copies nothing), or a static value an owning arm handed over. The release of a child is behind
/// a test that the child is counted, so the copy is passed by in the walk over the values
/// reaching the successor (<c>GRC_NO_SUCCESSORCELLBESIDEDEMOTEDARM</c>).
/// </summary>
public sealed partial class Lowering
{
    // The result of the last copy EmitArenaCopyOfReferenceCounted made behind its own test of the
    // source's representation, or -1.
    private int _wholeArenaCopyOfCounted = -1;

    private readonly Dictionary<object, HashSet<int>> _demotedCountedJoinArms = NewFunctionTempNotes();

    private int NoteDemotedCountedJoinArm(int copyTemp, bool owned)
    {
        if (owned
            && copyTemp == _wholeArenaCopyOfCounted
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCELLBESIDEDEMOTEDARM") is null)
        {
            NoteFunctionTemp(_demotedCountedJoinArms, copyTemp);
        }

        _wholeArenaCopyOfCounted = -1;
        return copyTemp;
    }

    private bool IsDemotedCountedJoinArm(int temp)
        => IsNotedFunctionTemp(_demotedCountedJoinArms, temp);

    // The back edge reading the notes is spliced in when the function ends, under the key its
    // body was lowered with only when that key was recorded for the function.
    private bool BodyNotedDemotedCountedJoinArms(object bodyKey)
        => _demotedCountedJoinArms.ContainsKey(bodyKey);
}
