namespace Ashes.Semantics;

// A newly produced counted value other than a string passed straight to a capability operation
// (`Op.op(build(i))` with `build` returning a counted list, tuple, data value, byte buffer or
// closure). Like a string, it is borrowed by the arm, a post takes references of its own, and
// nothing owned it at the perform site. It is released whole by its type once the arm's result is
// settled: behind a result that holds no heap value at all, behind a result whose type cannot hold
// any part of the argument, and behind a result the perform site adopted, which is a counted value
// owning every part it points at (GRC_NO_PERFORMFRESHHEAPARGUMENT).
public sealed partial class Lowering
{
    private void ReleaseFreshHeapArgumentOfPerform(int argumentTemp, TypeRef argumentType, int resultTemp, TypeRef resultType, bool resultAdopted)
    {
        TypeRef type = Prune(argumentType);
        if (!RuleSwitches.PERFORMFRESHHEAPARGUMENT
            || type is not (TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt or TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TFun)
            || ContainsUnresolvedLayoutType(type, [])
            || IsResourceBearing(type)
            || Prune(resultType) is TypeRef.TFun or TypeRef.TNever)
        {
            return;
        }

        if (resultAdopted || PerformResultHoldsNoHeapValue(resultType) || !ResultTypeMayHoldPartOf(resultType, type))
        {
            EmitRuntimeManagedChildDrop(argumentTemp, type);
        }
        else if (!GeneralRcEnabled)
        {
            return;
        }
        else
        {
            int ownedSlot = NewLocal();
            int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, parkedArgumentType: type);
            Emit(new IrInst.StoreLocal(ownedSlot, argumentTemp));
            GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, type);
            RegisterGeneralRcOwnedPredecessor(predecessorSlot, type, owned.Binders, ownedSlot);
            NoteParkedStageArgumentPredecessor(predecessorSlot, resultTemp);
        }

        _tempOwnershipFacts[argumentTemp] = _tempOwnershipFacts[argumentTemp] with
        {
            Ownership = LoweredTempOwnershipKind.Transferred,
        };
    }

    // A scalar, or a data type none of whose constructors has a field (`Unit`).
    private bool PerformResultHoldsNoHeapValue(TypeRef resultType)
        => CanArenaReset(resultType)
            || Prune(resultType) is TypeRef.TNamedType { TypeArgs.Count: 0 } named
                && named.Symbol.Constructors.Count > 0
                && named.Symbol.Constructors.All(constructor => constructor.Arity == 0);
}
