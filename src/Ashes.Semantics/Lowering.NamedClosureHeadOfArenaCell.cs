using Ashes.Frontend;

namespace Ashes.Semantics;

// A list cell that leaves its function holding a closure a let owns (`let f = mk(n) in [f]`) takes a
// reference of its own, since the let releases the closure on the way out. For a function type the
// closure data gate declines the cell stays in the arena, which releases nothing, and the return's
// copy looks for the closure only in the slots of call results, which the let has emptied: the
// reference was left to nobody. It is the cell's alone, as a closure a call produced right there is,
// so the cell stores the closure's arena copy and the reference is released with it the same way
// (Lowering.ArenaCellFreshClosureHeadCopy.cs, GRC_NO_NAMEDCLOSUREARENAHEAD).
public sealed partial class Lowering
{
    private static bool NamedClosureArenaHeadEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NAMEDCLOSUREARENAHEAD") is null;

    // The declined function type of a cell's head that is the reference just taken of a let's
    // closure and of nothing else; null for any other head.
    private TypeRef.TFun? IsRetainedLetClosureHead(Expr source, LoweredValue head)
        => NamedClosureArenaHeadEnabled
            && source is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, PerceusPatternOwner: false, IsResource: false, IsResourceBearing: false }
            && DefinitionOf(head.Temp) is IrInst.RcDup { RuntimeManaged: true }
            && !CollectsCallArgumentRetain(head.Temp)
            && !StoredIntoOwnedSlot(head.Temp)
                ? DeclinedClosedFunctionType(head.Type)
                : null;

    private TypeRef.TFun? DeclinedClosedFunctionType(TypeRef type)
        => ResolveTypeDeep(type) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && !ContainsUnresolvedLayoutType(function, [])
            && !IsClosureTypeAdmitted(function)
                ? function
                : null;
}
