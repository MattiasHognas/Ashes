namespace Ashes.Semantics;

// A function lowered while a loop's back-edge arguments are being lowered (a type copy or a
// specialization made on demand for a call in a successor, a lambda literal there) is a function
// of its own: its owned slots belong to no loop. Left with the enclosing loop as its back-edge
// loop, it registered them as that loop's slots, which its return releases by no rule, and saved
// predecessors for them it never released (GRC_NO_NESTEDFUNCTIONBACKEDGELOOP).
public sealed partial class Lowering
{
    private static bool NestedFunctionBackEdgeLoopEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDFUNCTIONBACKEDGELOOP") is null;

    // Saves the enclosing function's back-edge loop and clears it for the nested function; the
    // frame restores the saved loop when the nested function is done.
    private TcoContext? EnterNestedFunctionBackEdgeLoop()
    {
        TcoContext? saved = _generalRcBackEdgeLoop;
        if (NestedFunctionBackEdgeLoopEnabled)
        {
            _generalRcBackEdgeLoop = null;
        }

        return saved;
    }
}
