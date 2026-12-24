namespace Ashes.Semantics;

/// <summary>
/// A successor of a loop's closure parameter joined from arms of which some make a closure of their
/// own (<c>loop(i + 1)(if c then (let s = g(Unit) in given (u) -> s) else st)</c>). The back edge of a
/// parameter kept in the arena takes over the reference a successor brings, but asked that of the
/// value read back from the join only, and retained it: the reference the arm made the closure with was
/// released by no one, one closure with its captures for each round taking the arm. Each such arm keeps
/// its closure in a slot, empty where another arm ran, and the back edge moves the reference out of that
/// slot as out of any other owned slot of the round (<c>GRC_NO_SUCCESSORARMSBRINGCLOSURE</c>).
/// </summary>
public sealed partial class Lowering
{
    // The slot keeping what the arms brought, by the loop and the joined successor's temp.
    private readonly Dictionary<TcoContext, Dictionary<int, int>> _closuresBroughtBySuccessorArms = new(ReferenceEqualityComparer.Instance);

    // `drops` are the owners the back edge releases: a let that owns its closure hands it on with a
    // retain of its own.
    private void KeepClosuresBroughtBySuccessorArms(TcoContext tco, int[] successorTemps, List<OwnershipInfo> drops)
    {
        if (_inCoroutineBody
            || Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORARMSBRINGCLOSURE") is not null
            || !_ownedClosureLoopParameters.TryGetValue(tco, out List<OwnedClosureParameter>? parameters))
        {
            return;
        }

        HashSet<int> ownedElsewhere = [.. tco.ParamSlots, .. drops.Where(owner => owner.RuntimeManaged).Select(owner => owner.Slot)];
        foreach (OwnedClosureParameter parameter in parameters)
        {
            // The counted copy of a stage call written as the successor itself has a flag of its own.
            if (parameter.Ordinal >= successorTemps.Length || StageCopyMadeFlagOfSuccessor(successorTemps[parameter.Ordinal]) >= 0)
            {
                continue;
            }

            List<IrInst.StoreLocal> arms = [];
            CollectArmsBringingClosure(successorTemps[parameter.Ordinal], ownedElsewhere, arms, 0);
            if (arms.Count > 0 && KeepArmValues(arms, tco.BodyLabel) is >= 0 and int broughtSlot)
            {
                if (!_closuresBroughtBySuccessorArms.TryGetValue(tco, out Dictionary<int, int>? slots))
                {
                    slots = [];
                    _closuresBroughtBySuccessorArms[tco] = slots;
                }

                slots[successorTemps[parameter.Ordinal]] = broughtSlot;
            }
        }
    }

    // The stores of a join read once, or of a join inside it, whose value was made with a reference
    // that nothing but the store hands on. A let around the join (`let r = if .. in loop(i + 1)(r)`)
    // borrows it out of a slot of its own.
    private void CollectArmsBringingClosure(int joinedTemp, HashSet<int> ownedElsewhere, List<IrInst.StoreLocal> arms, int depth)
    {
        if (DefinitionOf(joinedTemp) is IrInst.Borrow borrow)
        {
            joinedTemp = borrow.SourceTemp;
        }

        if (depth >= 16
            || DefinitionOf(joinedTemp) is not IrInst.LoadLocal load
            || ownedElsewhere.Contains(load.Slot)
            || StoredIntoOwnedSlot(joinedTemp)
            || !IsReadOnce(load.Slot))
        {
            return;
        }

        foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList())
        {
            switch (DefinitionOf(store.Source))
            {
                case IrInst.MakeClosure { RuntimeManaged: true } or IrInst.CopyOutClosure { RuntimeManaged: true } when IsStoredOnlyInOneSlot(store.Source):
                    arms.Add(store);
                    break;
                // One kept beside the join already (KeepOwnedArms) is stored into its slot as well.
                case IrInst.LoadLocal or IrInst.Borrow when IsStoredOnlyInOneSlot(store.Source):
                    CollectArmsBringingClosure(store.Source, ownedElsewhere, arms, depth + 1);
                    break;
            }
        }
    }

    private int ClosureBroughtBySuccessorArms(TcoContext tco, int successorTemp)
        => _closuresBroughtBySuccessorArms.TryGetValue(tco, out Dictionary<int, int>? slots)
            ? slots.GetValueOrDefault(successorTemp, -1)
            : -1;
}
