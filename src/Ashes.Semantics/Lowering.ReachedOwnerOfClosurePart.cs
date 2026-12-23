namespace Ashes.Semantics;

// A generic function returning a value made of a list it owns beside a closure over the same list
// (`let f = delayList(names) in (x(names), f)`, `x` a parameter). The closure part is handed over as
// a counted copy with a reference of its own (Lowering.TupleClosureResultParts.cs), but the other
// part may be the list itself (`x` returning its argument), so the function could not release its
// reference and left it to nobody. It is handed to a caller that names the function with the owners
// behind the result, and released once the result is used up (GRC_NO_REACHEDOWNEROFCLOSUREPART).
public sealed partial class Lowering
{
    private static bool ReachedOwnerOfClosurePartEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_REACHEDOWNEROFCLOSUREPART") is null;

    // A tuple with a part of a variable's type is never counted data, so a closure in it borrows what
    // it captured even where the closure data gate admits its type.
    private bool HoldsClosureBesideOpenElement(TypeRef resultType)
        => ReachedOwnerOfClosurePartEnabled
            && OpenClosureResultOwnersEnabled
            && OwnersBesideOpenElementEnabled
            && Prune(resultType) is TypeRef.TTuple tuple
            && tuple.Elements.Any(element => IsTypeVariable(Prune(element)))
            && tuple.Elements.Any(element => Prune(element) is TypeRef.TFun);

    // The let owners such a closure captured that another part reaches, each in a slot of its own the
    // hand-over takes. The let's slot is read by nothing after the return.
    private void KeepReachedOwnersOfClosureParts(TypeRef resultType, List<int>? cells, List<int> normalizedParts, HashSet<int> reachedSlots)
    {
        if (!HoldsClosureBesideOpenElement(resultType)
            || CopiedClosurePartSources(cells, (TypeRef.TTuple)Prune(resultType), normalizedParts) is not { Count: > 0 } closureSources
            || !_escapingArenaClosureKeptOwners.TryGetValue(_inst, out List<OwnershipInfo>? owners))
        {
            return;
        }

        HashSet<int> captured = LocalSlotsReachingTemps(closureSources);
        foreach (OwnershipInfo owner in owners.Where(owner => owner.Type is { } type && captured.Contains(owner.Slot) && reachedSlots.Contains(owner.Slot) && !ContainsUnresolvedLayoutType(type, [])))
        {
            int ownedSlot = NewLocal();
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owner.Slot));
            Emit(new IrInst.StoreLocal(ownedSlot, valueTemp));
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(ownedSlot, Prune(owner.Type!), Loop: null, Branches: []));
            _ = _letOwnerSlotsBehindResult.Add((_inst, ownedSlot));
        }
    }
}
