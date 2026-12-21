namespace Ashes.Semantics;

// A let owner read by a local function stays unreleased when the let's value can hold a closure
// (ArenaClosureOwnerKept). A value that is a tuple literal built here
// (`let f = pairUp(1) in (f, 3)`) holds no borrow of the owner when each closure field is the
// counted closure a local function's call returned, which retained every enclosing owner it
// captured (ResultIsRetainingClosureOfLocalCall), and every other field's type holds no closure:
// the owner is released at the let's end (GRC_NO_RETAININGCLOSURETUPLERESULT).
public sealed partial class Lowering
{
    private bool ResultIsTupleOfRetainingClosures(int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RETAININGCLOSURETUPLERESULT") is not null
            || Prune(resultType) is not TypeRef.TTuple tuple)
        {
            return false;
        }

        int tupleTemp = ReturnedSingleStoreTemp(resultTemp);
        if (DefinitionOf(tupleTemp) is not IrInst.Alloc alloc || alloc.SizeBytes != tuple.Elements.Count * 8)
        {
            return false;
        }

        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            TypeRef element = Prune(tuple.Elements[index]);
            if (HoldsNoArenaClosure(element, new HashSet<string>(StringComparer.Ordinal)))
            {
                continue;
            }

            if (element is not TypeRef.TFun
                || SingleFieldStoreSource(tupleTemp, index * 8) is not int fieldTemp
                || !ResultIsRetainingClosureOfLocalCall(fieldTemp, element))
            {
                return false;
            }
        }

        return true;
    }

    // The one value stored at the offset of the aggregate the temp holds; null when it is stored
    // more than once or never.
    private int? SingleFieldStoreSource(int baseTemp, int offsetBytes)
    {
        int? source = null;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreMemOffset store && store.BasePtr == baseTemp && store.OffsetBytes == offsetBytes)
            {
                if (source is not null)
                {
                    return null;
                }

                source = store.Source;
            }
        }

        return source;
    }
}
