namespace Ashes.Semantics;

// A tuple literal's cell and a list cell are both a plain allocation of words, and a pair's second
// element lies where a list cell keeps its tail. The retain of a value feeding an arena list cell's
// tail is not withdrawn, because the cell releases that reference where the iteration ends; a pair
// releases nothing, so a loop parameter retained as the second element of an answered pair
// (`(Some(true), body)`) kept a reference no one released once the pair was copied out. The cells
// tuple literals allocate are noted, and a store into one is not a tail store
// (GRC_NO_TUPLECELLNOTLISTTAIL).
public sealed partial class Lowering
{
    private readonly Dictionary<object, HashSet<int>> _tupleLiteralCells = NewFunctionTempNotes();

    private void NoteTupleLiteralCell(int cellTemp)
    {
        if (RuleSwitches.TUPLECELLNOTLISTTAIL)
        {
            NoteFunctionTemp(_tupleLiteralCells, cellTemp);
        }
    }

    private bool IsTupleLiteralCell(int cellTemp)
        => IsNotedFunctionTemp(_tupleLiteralCells, cellTemp);
}
