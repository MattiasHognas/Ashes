using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A name a pattern bound to a part of an owned value (`s` of `match w with | Two(s, js) -> ..`)
    // resolves to that value's owner. Stored into a counted cell a tail self call is handed
    // (`lp(i + 1)(Name(s))`), the owner was taken as moved into the cell, though the cell holds the
    // part alone: nothing released the owner's own cell or its other parts, once a turn. The cell
    // takes a reference of its own to the part instead, and the owner is released at the back edge
    // with every other value of the iteration (GRC_NO_MATCHEDPARTINCOUNTEDCELL).
    private bool IsMatchedPartOfOwner(Expr.Var variable, OwnershipInfo owner)
        => Environment.GetEnvironmentVariable("GRC_NO_MATCHEDPARTINCOUNTEDCELL") is null
            && Lookup(variable.Name) is Binding.Local local
            && Prune(local.Type) is not TypeRef.TFun
            && _matchedPartSlots.Contains((owner, local.Slot));
}
