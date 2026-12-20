namespace Ashes.Semantics;

// A generic function whose result settles without its type variables (a string) but whose body
// binds a let of a heap type its variables leave unresolved (`let expanded = expandCases(cases)`,
// a list of tuples holding the generic arm parts): lowered generically, the let has no dropper for
// its layout and is never released. Such a function is copied per concrete instantiation at its
// saturating calls, as a function with an unresolved result layout is, so each copy releases the
// let as its resolved type does (GRC_NO_UNRESOLVEDLETTYPECOPIES).
public sealed partial class Lowering
{
    private static bool UnresolvedLayoutLetTypeCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNRESOLVEDLETTYPECOPIES") is null;

    // The lets lowered inside a function body whose value type had an unresolved heap layout.
    private int _unresolvedLayoutLetCount;

    private void NoteUnresolvedLayoutLet(TypeRef valueType)
    {
        TypeRef pruned = Prune(valueType);
        if (_lambdaDepth > 0 && !CanArenaReset(pruned) && ContainsUnresolvedLayoutType(pruned, []))
        {
            _unresolvedLayoutLetCount++;
        }
    }

    private bool BindsUnresolvedLayoutLet(int countBefore)
        => UnresolvedLayoutLetTypeCopiesEnabled && _unresolvedLayoutLetCount > countBefore;
}
