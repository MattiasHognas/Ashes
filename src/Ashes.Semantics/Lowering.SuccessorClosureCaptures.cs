namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure literal handed to the next iteration through a parameter rebuilt as a fresh closure
    // on every self-call: that parameter's slot holds a counted closure, and the closure is returned
    // by the loop as counted. A closure left in the arena there (one capturing an arena `let` value
    // or a `let` closure) was stored raw into the counted slot, and the caller of the loop reclaimed
    // its arena while it still held the returned closure. Such a capture is taken by a counted
    // closure as a closure escaping its scope takes it: an arena value of a type the environment can
    // copy is copied onto the counted heap (NormalizedArenaCaptureType), a counted `let` closure of
    // an admitted type is taken over (GRC_NO_SUCCESSORCLOSURETAKESCAPTURE).
    private bool SuccessorClosureTakesCapture(OwnershipInfo owned)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCLOSURETAKESCAPTURE") is not null
            || !SuccessorClosureOwnsLetCapturesEnabled
            || owned.IsResource
            || owned.IsResourceBearing
            || owned.Type is not { } type)
        {
            return false;
        }

        if (IsFunctionOwnership(owned))
        {
            return EscapingClosureTakesClosureOwner(owned) || IsArenaClosureOfCoveredLabel(owned);
        }

        TypeRef captureType = Prune(type);
        return !owned.RuntimeManaged
            && !CanArenaReset(captureType)
            && CanRuntimeNormalizeClosureCapture(captureType);
    }

    // A `let` bound to an arena closure whose label's normalizer copies every capture whatever is
    // admitted (its captures are scalars, strings or other copyable data, no closure): a counted
    // environment takes a complete copy of it onto the counted heap, released by the environment's
    // dropper, though its function type may not be admitted to reference-counted data
    // (GRC_NO_COVEREDARENACLOSURECAPTURE).
    private bool IsArenaClosureOfCoveredLabel(OwnershipInfo owned)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COVEREDARENACLOSURECAPTURE") is not null
            || !GeneralRcEnabled
            || owned is not { RuntimeManaged: false, IsResource: false, IsResourceBearing: false, IsDropped: false, Type: { } type }
            || Prune(type) is not TypeRef.TFun function
            || ContainsUnresolvedLayoutType(function, []))
        {
            return false;
        }

        bool stored = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.StoreLocal store || store.Slot != owned.Slot)
            {
                continue;
            }

            if (DefinitionOf(store.Source) is not IrInst.MakeClosure make
                || !_closureLabelCoverage.TryGetValue(make.FuncLabel, out List<TypeRef>? dependencies)
                || dependencies is not { Count: 0 })
            {
                return false;
            }

            stored = true;
        }

        return stored;
    }

    // A reference-counted closure slot whose successor was left in the arena (a closure literal the
    // counted request declined, such as one capturing a `let` arena closure) got no copy at the back
    // edge: the raw arena closure went into the counted slot, its active flag was never set, and the
    // loop returned it as counted, so its caller reclaimed the arena under it. The successor is
    // copied onto the counted heap here, as any arena successor of a counted slot is, when its type
    // is admitted to reference-counted data: every closure of that type carries the
    // environment-owned-when-copied bit, so the copy holds references of its own and the arena
    // window can be reset behind it (GRC_NO_ARENASUCCESSORCLOSURECOPY).
    private bool BackEdgeCopiesArenaSuccessorClosure(PendingTcoReset info, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCLOSURECOPY") is null
            && GeneralRcEnabled
            && !info.PassThrough[index]
            && info.RuntimeManagedClosureActiveSlots[index] >= 0
            && Prune(info.ArgTypes[index]) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && IsClosureDataAdmissible(function);
}
