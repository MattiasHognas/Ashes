namespace Ashes.Semantics;

// Notes lowering takes about a temp (an argument passed as its arena copy, a fresh head an owned
// slot keeps, an inlined call's result, a consumed counted token, a marker a branch released) and
// reads back later in the same function. Temps are numbered per function, so the notes are kept per
// function: under one program-wide set, a temp noted in one function answered for the unrelated temp
// of the same number in every function lowered after it. A counted argument that met the number of an
// earlier function's arena copy was then passed without its ownership word, and the reference
// retained for the call was released by nobody; which functions were hit changed with every
// function lowered before them. The function is told by the key the pattern-owner duplicate sets
// use (GRC_NO_FUNCTIONSCOPEDTEMPNOTES).
public sealed partial class Lowering
{
    private static readonly object ProgramWideTempNotes = new();

    private object TempNoteScopeKey
        => Environment.GetEnvironmentVariable("GRC_NO_FUNCTIONSCOPEDTEMPNOTES") is null
            ? PatternOwnerDuplicateScopeKey
            : ProgramWideTempNotes;

    private static Dictionary<object, HashSet<int>> NewFunctionTempNotes() => new(ReferenceEqualityComparer.Instance);

    private void NoteFunctionTemp(Dictionary<object, HashSet<int>> notes, int temp)
    {
        object key = TempNoteScopeKey;
        if (!notes.TryGetValue(key, out HashSet<int>? temps))
        {
            temps = [];
            notes[key] = temps;
        }

        temps.Add(temp);
    }

    private bool IsNotedFunctionTemp(Dictionary<object, HashSet<int>> notes, int temp)
        => notes.TryGetValue(TempNoteScopeKey, out HashSet<int>? temps) && temps.Contains(temp);

    private bool TakeFunctionTempNote(Dictionary<object, HashSet<int>> notes, int temp)
        => notes.TryGetValue(TempNoteScopeKey, out HashSet<int>? temps) && temps.Remove(temp);
}
