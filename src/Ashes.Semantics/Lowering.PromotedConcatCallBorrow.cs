namespace Ashes.Semantics;

// `let s = t + str(n) in carried(n - 1)(s)(mk(s))`: the concatenation is promoted onto the counted
// heap once the loop parameter it is handed to is placed there, after `mk(s)` was lowered with `s`
// an arena text. That call passes no ownership word, so its callee takes the text as borrowed, and
// whatever keeps it (the copy of the closure `mk` answers) takes a reference of its own. With the
// `let` now an owner, lifetime placement gave the call a reference as if the callee consumed one:
// a text a round, released by nobody. Such a call is recorded as borrowing its argument
// (GRC_NO_PROMOTEDCONCATCALLBORROWS).
public sealed partial class Lowering
{
    private void BorrowPromotedConcatOwnersInCalls(HashSet<int> ownerSlots)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_PROMOTEDCONCATCALLBORROWS") is not null)
        {
            return;
        }

        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.CallClosure { RuntimeManagedArgumentFlagTemp: < 0 } call
                && ReadsPromotedConcatOwner(call.ArgTemp, ownerSlots))
            {
                _borrowedArgumentCalls.Add(call);
            }
        }
    }

    private bool ReadsPromotedConcatOwner(int temp, HashSet<int> ownerSlots)
        => DefinitionOf(temp) switch
        {
            IrInst.Borrow borrow => ReadsPromotedConcatOwner(borrow.SourceTemp, ownerSlots),
            IrInst.LoadLocal load => ownerSlots.Contains(load.Slot),
            _ => false,
        };
}
