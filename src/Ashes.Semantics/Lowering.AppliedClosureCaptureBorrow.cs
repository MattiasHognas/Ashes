using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure hands a capture it reads to its result without a reference: `given (x) -> (x, text)`
// builds an arena tuple pointing at the text its environment owns. A let owning such a closure on
// the reference-counted heap released it at the end of its scope, and the value the scope yields
// (`let f = deep(2) in f(1)`, which `deep(2)(1)` is lowered as) still pointed at the text the
// release freed. Where the let's body applies the closure and yields a value with heap parts that no
// one owns, the closure outlives the let: outside a loop its local becomes an owned slot of the
// function, released behind the function's result or handed over with it; in a loop it is kept for
// the iteration and released at the back edge, unless a successor can hold a part of what the
// application yielded: then it goes onto a list beside the loop, one cell an iteration, released
// when the function returns (GRC_NO_APPLIEDCLOSURECAPTUREBORROW).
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

        if ((_tcoCtx ?? _generalRcBackEdgeLoop) is null)
        {
            if (!_generalRcOwnedSlots.Exists(owned => owned.Slot == owner.Slot))
            {
                RegisterGeneralRcOwnedSlot(owner.Slot, function);
            }
        }
        else
        {
            KeepAppliedClosureForTheIteration(owner.Slot, function, result.Temp);
        }

        owner.ReleaseKind = ResourceReleaseKind.Moved;
    }

    // The closures a loop's iteration applied, by the owned slot keeping each: the value the
    // application yielded, and the slot of the list that keeps the closures a successor borrows from.
    private readonly Dictionary<int, (int ClosureSlot, int KeptSlot)> _appliedClosureIterationSlots = [];

    // In a loop the closure sits in an owned slot of the iteration, which each back edge empties,
    // beside a list that is released when the function returns unless the function's result reaches
    // the application's value.
    private void KeepAppliedClosureForTheIteration(int closureSlot, TypeRef function, int resultTemp)
    {
        int closureTemp = NewTemp();
        Emit(new IrInst.LoadLocal(closureTemp, closureSlot));
        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, closureTemp));
        KeepSlotForTheIteration(ownedSlot, closureSlot, function, resultTemp);
    }

    // An owned slot of the iteration, emptied by each back edge: `closureSlot` is the local the
    // value is read out of besides, `resultTemp` what a result reaching the list was built from.
    private void KeepSlotForTheIteration(int ownedSlot, int closureSlot, TypeRef function, int resultTemp)
    {
        RegisterGeneralRcOwnedSlot(ownedSlot, function);
        int keptSlot = NewLocal();
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            keptSlot,
            new TypeRef.TList(function),
            Loop: null,
            Branches: [],
            HandedOwnersOf: resultTemp));
        _appliedClosureIterationSlots[ownedSlot] = (closureSlot, keptSlot);
    }

    private bool IsAppliedClosureIterationSlot(GeneralRcOwnedSlot owned)
        => !owned.Predecessor && _appliedClosureIterationSlots.ContainsKey(owned.Slot);

    // At a back edge: an iteration's applied closure is released where no successor can hold a part
    // of what the application yielded, since nothing else of the iteration outlives the edge. A
    // successor is out of the question when it is an inline value, the parameter handed on as it
    // is (it predates the iteration), or a parameter this path normalized onto the
    // reference-counted heap (it holds references of its own); any other is followed back through
    // the values it was built from, and reaches the closure when one of them is read out of the
    // closure's slot, as the application's value is. A closure a successor reaches moves onto the
    // list, one cell an iteration.
    private void EmitAppliedClosureBackEdgeDrops(PendingTcoReset info, List<GeneralRcOwnedSlot> appliedSlots, bool successorsNormalized)
    {
        if (appliedSlots.Count == 0)
        {
            return;
        }

        List<int> holders = [];
        for (int index = 0; index < info.ArgTypes.Length; index++)
        {
            if (!CanArenaReset(Prune(info.ArgTypes[index]))
                && !info.PassThrough[index]
                && !(successorsNormalized && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc))
            {
                holders.Add(info.ArgTemps[index]);
            }
        }

        HashSet<int> reached = holders.Count == 0 ? [] : LocalSlotsReachingTemps(holders);
        foreach (GeneralRcOwnedSlot owned in appliedSlots)
        {
            (int closureSlot, int keptSlot) = _appliedClosureIterationSlots[owned.Slot];
            if (!reached.Contains(owned.Slot) && !reached.Contains(closureSlot))
            {
                EmitGeneralRcOwnedSlotDrops([owned]);
                continue;
            }

            int closureTemp = NewTemp();
            Emit(new IrInst.LoadLocal(closureTemp, owned.Slot));
            string doneLabel = NewLabel("applied_closure_kept_none");
            EmitSkipUnlessReferenceCounted(closureTemp, doneLabel);
            int previousTemp = NewTemp();
            Emit(new IrInst.LoadLocal(previousTemp, keptSlot));
            int keptTemp = NewTemp();
            Emit(new IrInst.Alloc(keptTemp, 16, RuntimeManaged: true));
            Emit(new IrInst.StoreMemOffset(keptTemp, 0, closureTemp));
            Emit(new IrInst.StoreMemOffset(keptTemp, 8, previousTemp));
            Emit(new IrInst.StoreLocal(keptSlot, keptTemp));
            Emit(new IrInst.Label(doneLabel));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        }
    }
}
