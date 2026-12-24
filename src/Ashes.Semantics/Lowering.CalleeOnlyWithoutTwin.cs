namespace Ashes.Semantics;

/// <summary>
/// A dispatcher copying a counted closure into the arena knows every label of the closure's type, and
/// each of them has a twin, a second lowering of its whole body with every local function in it. A
/// top-level function that is only ever called (<c>let wrapOf (n: Int) = ..</c>, called by the
/// program's last expression) was such a label for being an <c>Int -> Int</c> like the closures the
/// program copies: all it consists of was compiled twice. A label whose closures are only called
/// (Lowering.CalleeOnlyClosureLabels.cs) is met by no dispatcher and has no twin
/// (<c>GRC_NO_CALLEEONLYWITHOUTTWIN</c>).
/// </summary>
public sealed partial class Lowering
{
    private HashSet<string> _labelsWithoutArenaTwin = new(StringComparer.Ordinal);

    // Once the program is lowered and before the first dispatcher is made. The dispatchers and
    // twins made afterwards make no other use of such a label: a twin reads the captures its source
    // reads, and a label a closure captures that has a twin itself is a value there.
    private void CollectLabelsWithoutArenaTwin()
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CALLEEONLYWITHOUTTWIN") is null && _arenaClosureCopyDispatchers.Count > 0)
        {
            _labelsWithoutArenaTwin = CollectCalleeOnlyClosureLabels(
                [new IrFunction("_start_main", _inst, _nextLocalSlot, _nextTempSlot, HasEnvAndArgParams: false), .. _funcs]);
        }
    }
}
