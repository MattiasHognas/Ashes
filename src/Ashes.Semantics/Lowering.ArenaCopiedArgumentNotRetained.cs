namespace Ashes.Semantics;

// An argument a call passes as an arena copy (CopyArgumentKeptByDeclinedClosureResult and the rules
// it dispatches to) is no counted value, whatever the source expression it was copied from names: a
// pattern binding of a counted list, a let owner. The retain rules of the call ask the expression,
// so they incremented a count word the arena copy does not have and handed the copy to the callee
// under its adoption flag; an entry-normalized callee then stored the arena pointer in the counted
// environment of the closure it returned, and the caller's restore released the copy behind it. The
// copy is passed with no ownership word instead, as a literal is: a callee that normalizes its
// parameter makes the counted copy its closure owns, and any other callee reads the arena copy
// within the call as before (GRC_NO_ARENACOPIEDARGUMENTNOTRETAINED).
public sealed partial class Lowering
{
    private static bool ArenaCopiedArgumentNotRetainedEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACOPIEDARGUMENTNOTRETAINED") is null;

    private readonly Dictionary<object, HashSet<int>> _arenaCopiedArgumentTemps = NewFunctionTempNotes();

    private void NoteArenaCopiedArgument(int originalTemp, int passedTemp)
    {
        if (passedTemp != originalTemp)
        {
            NoteFunctionTemp(_arenaCopiedArgumentTemps, passedTemp);
        }
    }

    private bool IsArenaCopiedArgument(int argumentTemp)
        => ArenaCopiedArgumentNotRetainedEnabled && IsNotedFunctionTemp(_arenaCopiedArgumentTemps, argumentTemp);
}
