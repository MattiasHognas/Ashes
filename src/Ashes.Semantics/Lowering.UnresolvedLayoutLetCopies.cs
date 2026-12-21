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

    // A let lowered inside an element specialization or type copy generated while the function
    // body lowers belongs to that copy, not to the function being registered: counted, it made a
    // monomorphic function calling a constrained one a full copy candidate, and its routed copy
    // kept cells the shared body releases (GRC_NO_OWNUNRESOLVEDLETSONLY).
    private void NoteUnresolvedLayoutLet(TypeRef valueType)
    {
        TypeRef pruned = Prune(valueType);
        if (_lambdaDepth > 0
            && (_elementSpecializationDepth == 0 || Environment.GetEnvironmentVariable("GRC_NO_OWNUNRESOLVEDLETSONLY") is not null)
            && !CanArenaReset(pruned)
            && ContainsUnresolvedLayoutType(pruned, []))
        {
            _unresolvedLayoutLetCount++;
        }
    }

    private bool BindsUnresolvedLayoutLet(int countBefore)
        => UnresolvedLayoutLetTypeCopiesEnabled && _unresolvedLayoutLetCount > countBefore;
}
