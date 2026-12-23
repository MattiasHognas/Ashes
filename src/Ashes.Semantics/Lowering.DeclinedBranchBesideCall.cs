using Ashes.Frontend;

namespace Ashes.Semantics;

// An `if` between a let-bound counted closure of a declined type and a call over another such
// closure (`if c then wrap(g)("w") else k`): the closure the call returns holds `g` uncounted, so it
// is an arena value and the join is one. The branch returning `k` kept a reference of its own for
// the join, the function then returned a counted closure, and the values both closures were built
// from stayed with the function, which cannot tell whether a counted result borrows them. The
// branch hands the join the arena copy of `k` instead, as it does beside an arena closure, and the
// function's independent copy of the result releases everything behind it
// (GRC_NO_DECLINEDBRANCHBESIDECALL). A call naming no counted closure of a declined type may hand
// over a closure of its own and is left alone.
public sealed partial class Lowering
{
    private bool IsCallOverCountedDeclinedClosure(Expr.Call call)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_DECLINEDBRANCHBESIDECALL") is not null)
        {
            return false;
        }

        foreach (string name in FreeVars(call, new HashSet<string>(StringComparer.Ordinal)))
        {
            if (LookupOwnedValue(name) is { RuntimeManaged: true, IsDropped: false, Type: { } type }
                && ResolveTypeDeep(type) is TypeRef.TFun function
                && !HasFreeTypeVariables(function)
                && !IsClosureTypeAdmitted(function))
            {
                return true;
            }
        }

        return false;
    }
}
