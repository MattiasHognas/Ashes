using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure hands a capture it reads to its result without a reference: `given (x) -> (x, text)`
// builds an arena tuple pointing at the text its environment owns. A let owning such a closure on
// the reference-counted heap released it at the end of its scope, and the value the scope yields
// (`let f = deep(2) in f(1)`, which `deep(2)(1)` is lowered as) still pointed at the text the
// release freed. Where the let's body applies the closure and yields a value with heap parts that no
// one owns, the closure outlives the let: outside a loop its local becomes an owned slot of the
// function, released behind the function's result or handed over with it; in a loop it is kept for
// the iteration when the loop hands on only scalars, and otherwise goes onto a list beside the loop,
// one cell an iteration, with the same end (GRC_NO_APPLIEDCLOSURECAPTUREBORROW).
public sealed partial class Lowering
{
    private static bool AppliedClosureCaptureBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDCLOSURECAPTUREBORROW") is null;

    // At the end of a let: its owner outlives it where the scope's value reads it, as a closure
    // that captured it or as the result of applying it.
    private void KeepOwnerBorrowedByScopeResult(Expr.Let let, (int Temp, TypeRef Type) result)
    {
        KeepOwnerBorrowedByEscapingArenaClosure(let.Name, result);
        KeepAppliedClosureBehindBorrowingResult(let, result);
    }

    private void KeepAppliedClosureBehindBorrowingResult(Expr.Let let, (int Temp, TypeRef Type) result)
    {
        if (!AppliedClosureCaptureBorrowEnabled
            || !GeneralRcEnabled
            || _collectInferredTraitElaboration
            || LookupOwnedValue(let.Name) is not
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                ReleaseKind: ResourceReleaseKind.None,
                PerceusPatternOwner: false,
                PlacedPatternOwnerRelease: null,
                Type: { } type,
            } owner
            || Prune(type) is not TypeRef.TFun function
            || owner.FrameDepth != _lambdaDepth
            || CanArenaReset(Prune(result.Type))
            || IsRuntimeManagedResultTemp(result.Temp)
            || !HoldsNoArenaClosure(result.Type, new HashSet<string>(StringComparer.Ordinal))
            || !AppliesName(let.Body, let.Name))
        {
            return;
        }

        if ((_tcoCtx ?? _generalRcBackEdgeLoop) is not { } loop)
        {
            if (!_generalRcOwnedSlots.Exists(owned => owned.Slot == owner.Slot))
            {
                RegisterGeneralRcOwnedSlot(owner.Slot, function);
            }
        }
        else
        {
            int closureTemp = NewTemp();
            Emit(new IrInst.LoadLocal(closureTemp, owner.Slot));
            if (loop.ParamTypes.Count == loop.ParamCount && loop.ParamTypes.Values.All(parameter => CanArenaReset(Prune(parameter))))
            {
                KeepAppliedClosureForOneIteration(closureTemp, function);
            }
            else
            {
                KeepOwnerBehindArenaValue(closureTemp, function, result.Temp);
            }
        }

        owner.ReleaseKind = ResourceReleaseKind.Moved;
    }

    // A loop whose parameters are all scalars hands no value on to its next iteration, so nothing
    // an iteration's closure owns is read after the back edge: the closure sits in an owned slot
    // whose earlier value the back edge releases, and memory stays flat.
    private void KeepAppliedClosureForOneIteration(int closureTemp, TypeRef.TFun function)
    {
        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        Emit(new IrInst.StoreLocal(ownedSlot, closureTemp));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, function);
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, function, owned.Binders, ownedSlot);
    }
}
