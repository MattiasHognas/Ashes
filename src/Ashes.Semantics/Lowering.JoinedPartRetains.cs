namespace Ashes.Semantics;

// `(match make(i) with | (f, s) -> if i > 5 then Held(f)(s) else Held(f)("abc")) :: acc`: the counted
// cell stores a copy of the arena constructor a branch built, with references of its own, and the
// references the constructor took for its fields are garbage behind that copy. They were released
// for a constructor written as the head itself; through the join only the value read back was seen,
// and each round leaked them. The head, an element of a tuple head (`(match .., i) :: acc`) and a
// field of a counted parent now release them per arm, as a let copying such a join does
// (ReleaseRetainsOfJoinedArenaCells). GRC_NO_JOINEDPARTRETAINS switches it off here,
// GRC_NO_JOINEDARENACELLRETAINS everywhere.
public sealed partial class Lowering
{
    // Whether the value was read back from a slot, in which case there is no constructor to look at.
    private bool ReleaseRetainsOfJoinedPart(int valueTemp)
    {
        if (_inCoroutineBody
            || Environment.GetEnvironmentVariable("GRC_NO_JOINEDPARTRETAINS") is not null
            || DefinitionOf(valueTemp) is not IrInst.LoadLocal)
        {
            return false;
        }

        ReleaseRetainsOfJoinedArenaCells(valueTemp);
        return true;
    }

    // `(Held(f)(s), i) :: acc`: the constructors an arena tuple holds were copied with it, so what they
    // took goes behind the tuple's copy as well. A reference kept outside the constructor is left to
    // whoever keeps it (GRC_NO_TUPLEELEMENTCELLRETAINS).
    private void ReleaseRetainsOfTupleElementCells(int tupleTemp)
    {
        if (_inCoroutineBody
            || Environment.GetEnvironmentVariable("GRC_NO_TUPLEELEMENTCELLRETAINS") is not null
            || !IsArenaCellConstruction(tupleTemp))
        {
            return;
        }

        foreach (IrInst.StoreMemOffset element in _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == tupleTemp).ToList())
        {
            if (DefinitionOf(element.Source) is IrInst.Alloc { RuntimeManaged: false })
            {
                ReleaseRetainsOfTupleElementCells(element.Source);
            }
            else
            {
                ReleaseNormalizedHeadConstructorDuplicates(element.Source, exceptKept: true);
            }
        }
    }
}
