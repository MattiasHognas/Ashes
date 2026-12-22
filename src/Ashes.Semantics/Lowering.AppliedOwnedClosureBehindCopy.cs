namespace Ashes.Semantics;

// The copy of a returned arena aggregate that replaces each counted closure by its arena copy
// (Lowering.ReturnedAggregateOwnedClosureCopy.cs) stores an arena closure as it is, taking it to
// borrow no owned closure. The arena closure an owned closure returns when applied does: its stage
// reads the applied closure's environment (`let g = pair(src) in (g(2), g(3))`, `g` handed over
// counted, each `g(k)` an arena closure reading the string `g` captured). Released behind that copy,
// `g` took the string the returned closures read. So does the arena closure a call builds over an
// owned closure passed to it (`(wrap(g)("a"), wrap(g)("b"))`), and an arena closure literal
// capturing it. An owned closure this function applied, passed on or captured is released only
// behind the independent copy, which copies arena closures too; where that copy is not made or
// declines, its slot is kept (GRC_NO_APPLIEDOWNEDCLOSUREBEHINDCOPY).
public sealed partial class Lowering
{
    private static bool AppliedOwnedClosureBehindCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDOWNEDCLOSUREBEHINDCOPY") is null;

    private List<GeneralRcOwnedSlot> AppliedOwnedClosureSlots(List<GeneralRcOwnedSlot> slots)
    {
        if (!AppliedOwnedClosureBehindCopyEnabled || slots.Count == 0)
        {
            return [];
        }

        HashSet<int> constants = [.. _inst.OfType<IrInst.LoadConstInt>().Select(constant => constant.Target)];
        return [.. slots.Where(owned => IsAppliedOwnedClosureSlot(owned.Slot, constants))];
    }

    // Whether a call applies the slot's value, or takes it as its argument, for a result that can
    // hold a reference, or an arena closure literal captures it: the value is followed through the
    // locals it is stored in beside the slot (the `let` naming it) and their reads.
    private bool IsAppliedOwnedClosureSlot(int slot, HashSet<int> constants)
    {
        HashSet<int> slots = [slot];
        HashSet<int> temps = [];
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (IrInst instruction in _inst)
            {
                grew |= instruction switch
                {
                    IrInst.StoreLocal store when constants.Contains(store.Source) => false,
                    IrInst.StoreLocal store when slots.Contains(store.Slot) => temps.Add(store.Source),
                    IrInst.StoreLocal store when temps.Contains(store.Source) => slots.Add(store.Slot),
                    IrInst.LoadLocal load when slots.Contains(load.Slot) => temps.Add(load.Target),
                    IrInst.Borrow borrow when temps.Contains(borrow.SourceTemp) => temps.Add(borrow.Target),
                    _ => false,
                };
            }
        }

        HashSet<int> arenaEnvironments = [.. _inst.OfType<IrInst.MakeClosure>().Where(make => !make.RuntimeManaged).Select(make => make.EnvPtrTemp)];
        return _inst.Exists(instruction => instruction switch
        {
            IrInst.CallClosure call => !_resultIndependentArgumentCalls.ScalarResults.Contains(call)
                && (temps.Contains(call.ClosureTemp) || (temps.Contains(call.ArgTemp) && !HoldsNothingOfItsArgument(call))),
            IrInst.CallKnown call => (temps.Contains(call.ArgTemp) || temps.Contains(call.EnvTemp)) && !HoldsNothingOfItsArgument(call),
            IrInst.StoreMemOffset store => temps.Contains(store.Source) && arenaEnvironments.Contains(store.BasePtr),
            _ => false,
        });
    }

    // A call whose result holds nothing of its argument, or is that argument (an identity call's
    // result is the closure the aggregate stores, which the copy replaces).
    private bool HoldsNothingOfItsArgument(IrInst call)
        => _resultIndependentArgumentCalls.Contains(call) || _identityCallsOfClosures.Contains(call);
}
