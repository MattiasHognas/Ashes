using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArenaCellOwnedCallHeadEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENACELLOWNEDCALLHEAD") is null;

    // A call's owned result of the contract's types consed straight onto a loop's successor that
    // stays in the arena (`fact(name)(step) :: facts` handed on as a parameter the loop keeps in the
    // arena because a closure captures a popped head): the result is kept in an owned slot, which the
    // back edge leaves alone while an arena successor may name its type, and the arena cell releases
    // nothing, so each iteration's value was never released. The call expression has no other
    // reader, so the cell stores an arena deep copy and the owned slot is released right away (and
    // cleared, so no later release of the slot sees it).
    private LoweredValue? TryCopyOwnedCallResultHeadIntoArenaCell(Expr.Cons cons, LoweredValue head, LoweredValueRequest request, bool lateDuplicate)
    {
        if (!ArenaCellOwnedCallHeadEnabled
            || !GeneralRcEnabled
            || lateDuplicate
            || cons.Head is not Expr.Call
            || _tcoArgumentDestination is not { } destination
            || !ReferenceEquals(_tcoArgumentExpression, cons)
            || destination.Loop.IsRuntimeManagedSlot(destination.Slot)
            || IsBackEdgeCopiedCell(cons)
            || (request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
                && IsRuntimeManageableListElement(head.Type, head.Temp)))
        {
            return null;
        }

        TypeRef headType = Prune(head.Type);
        if (headType is not TypeRef.TNamedType named
            || BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            || !IsGeneralRcValueType(named)
            || ContainsUnresolvedLayoutType(named, [])
            || !IsDeepCopyOutSafeType(named)
            || DefinitionOf(head.Temp) is not IrInst.LoadLocal load
            || _generalRcOwnedSlots.Find(owned => owned.Slot == load.Slot && !owned.Predecessor) is not { } ownedSlot)
        {
            return null;
        }

        int copiedTemp = EmitDeepCopyBehindRelease(head.Temp, named);
        EmitGeneralRcOwnedSlotDrops([ownedSlot]);
        if (_tempOwnershipFacts.TryGetValue(head.Temp, out LoweredTempOwnershipFact? fact))
        {
            _tempOwnershipFacts[head.Temp] = fact with { Ownership = LoweredTempOwnershipKind.Transferred };
        }

        return CreateLoweredValue(copiedTemp, head.Type);
    }
}
