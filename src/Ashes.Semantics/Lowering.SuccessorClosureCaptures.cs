namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure position the placement left in the arena (`fold(step + 1)(rest)(given (_) -> first)`
    // beside a sibling that blocks it: the popped stack stays in the arena since a closure captures
    // its head) is not a counted slot: nothing releases the slot's predecessor at the back edge, and
    // the loop's caller does not release the closure it returns. A literal built counted for it was
    // never released, with its environment and the counted copy of the head it took, so such a
    // literal stays in the arena with the stack it reads (GRC_NO_ARENACLOSUREPOSITIONLITERAL).
    private bool ClosurePositionKeptInArena(TcoContext tco, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACLOSUREPOSITIONLITERAL") is null
            && index < tco.ParamSlots.Count
            && tco.ParamPlacements.TryGetValue(tco.ParamSlots[index], out TcoParamPlacementState? placement)
            && placement.Current is { Representation: TcoPlacementRepresentation.Arena }
            && !ClosurePositionPromotedAfterBody(tco, index);

    // The placement a self-call meets is not the final one: a position whose type, or a sibling's,
    // was still open at the loop's entry is recorded as an arena one, and is placed again once the
    // body is lowered. A literal left in the arena for such a position would sit in a counted slot,
    // so the later decision is made here from the types known by now: nothing restricts the
    // position, and no sibling that stays in the arena blocks it. A sibling of a type still open
    // blocks nothing yet (GRC_NO_UNSETTLEDCLOSUREPOSITION). A loop that suspends never counts a
    // closure position, whatever its siblings are: a literal built counted for one was released by
    // nobody, a closure and its environment each round (GRC_NO_SUSPENDINGLOOPARENACLOSURE).
    private bool ClosurePositionPromotedAfterBody(TcoContext tco, int index)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNSETTLEDCLOSUREPOSITION") is not null
            || (tco.CoroutineLoopFollowsContract && Environment.GetEnvironmentVariable("GRC_NO_SUSPENDINGLOOPARENACLOSURE") is null))
        {
            return false;
        }

        TypeRef?[] types = ResolveTcoParamTypes(_scopes.Peek(), tco);
        var counted = new bool[types.Length];
        for (int ordinal = 0; ordinal < types.Length; ordinal++)
        {
            if (types[ordinal] is TypeRef.TVar)
            {
                types[ordinal] = null;
            }

            int slot = tco.ParamSlots[ordinal];
            TcoParamStaticFacts facts = tco.ParamFacts[slot];
            bool placeable = facts.HasVisibleBinding
                && GetTcoPlacementRestriction(tco, facts, applyReuseRestrictions: false) == TcoPlacementReason.Eligible;
            if (ordinal == index)
            {
                if (!placeable)
                {
                    return false;
                }

                counted[ordinal] = true;
                continue;
            }

            counted[ordinal] = tco.IsRuntimeManagedSlot(slot)
                || placeable
                && types[ordinal] is { } type and not TypeRef.TFun
                && EvaluateTcoRcEligibility(tco, facts, type, includeFreshClosures: true) is { OwnershipShapeEligible: true, ResolvedLayoutEligible: true };
        }

        return FindBlockingSiblingForCandidate(tco, types, counted, index) is null;
    }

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
                || dependencies is not { Count: 0 }
                || !CopiesItsLetLiteralCaptures(make.FuncLabel))
            {
                return false;
            }

            stored = true;
        }

        return stored;
    }

    // A loop's closure position rebuilt as a literal takes a counted slot whether or not the general
    // contract is on: it is off in code a parallel worker may run and in a whole program some handler
    // of which can leave a post that owns nothing. The rules keeping an arena closure out of that slot
    // asked for the contract, so there the loop released, or returned as counted, a closure of its own
    // or its caller's arena (GRC_NO_CLOSURESLOTRULESOUTSIDECONTRACT).
    private bool ClosureSlotRulesApply
        => GeneralRcEnabled || Environment.GetEnvironmentVariable("GRC_NO_CLOSURESLOTRULESOUTSIDECONTRACT") is null;

    private bool BackEdgeLeavesSlot(PendingTcoReset info, int index)
        => info.PassThrough[index] || BackEdgeLeavesClosureSlot(info, index);

    // A back edge handing a counted closure position its own parameter, beside another that rebuilds
    // it (`if c then go(i - 1)(f) else go(i - 1)(given (k) -> ..)`). The slot keeps what it holds: a
    // closure it owns, or, while its active flag is unset, the caller's, which lies below the loop's
    // arena window. A retain and a release in its place counted a reference in the caller's arena
    // closure and marked the slot as owning it (GRC_NO_HANDEDONCLOSURESLOT).
    private bool BackEdgeLeavesClosureSlot(PendingTcoReset info, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDONCLOSURESLOT") is null
            && info.RuntimeManagedClosureActiveSlots[index] >= 0
            && info.RuntimeManagedPredecessorAliases[index]
            && Prune(info.ArgTypes[index]) is TypeRef.TFun
            && DefinitionOf(info.ArgTemps[index]) is IrInst.LoadLocal { Slot: int slot }
            && slot == info.ParamSlots[index];

    // A reference-counted closure slot whose successor was left in the arena (a closure literal the
    // counted request declined, such as one capturing a `let` arena closure) got no copy at the back
    // edge: the raw arena closure went into the counted slot, its active flag was never set, and the
    // loop returned it as counted, so its caller reclaimed the arena under it. The successor is
    // copied onto the counted heap here, as any arena successor of a counted slot is, when its type
    // is admitted to reference-counted data: every closure of that type carries the
    // environment-owned-when-copied bit, so the copy holds references of its own and the arena
    // window can be reset behind it (GRC_NO_ARENASUCCESSORCLOSURECOPY). The slot is counted outside
    // the general contract too, and the copy needs nothing of it.
    private bool BackEdgeCopiesArenaSuccessorClosure(PendingTcoReset info, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCLOSURECOPY") is null
            && ClosureSlotRulesApply
            && !info.PassThrough[index]
            && info.RuntimeManagedClosureActiveSlots[index] >= 0
            && Prune(info.ArgTypes[index]) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && IsClosureDataAdmissible(function);

    // A parameter every self-call rebuilds as a closure literal takes a counted slot on the promise
    // that each literal is built counted. A literal the counted request declined (one capturing a
    // tuple or record that holds a closure, which no environment normalizer copies) stays in the
    // arena, and when it has no normalizer and its type is not admitted the back edge cannot copy
    // it either: the raw arena closure sat in the counted slot and the loop returned it as counted,
    // so its caller released a cell nobody retained and reclaimed the arena under it. Such a
    // position keeps the arena placement, as a chain of closures does
    // (GRC_NO_DECLINEDSUCCESSORSLOT).
    private bool SuccessorClosureStaysInArena(TcoContext tco, int ordinal, TypeRef parameterType)
    {
        if (WorkerSuccessorCopyReachesPreviousClosure(tco, ordinal, Prune(parameterType)))
        {
            _ = _declinedSuccessorLoops.Add(tco);
            return true;
        }

        if (Environment.GetEnvironmentVariable("GRC_NO_DECLINEDSUCCESSORSLOT") is not null
            || !ClosureSlotRulesApply)
        {
            return false;
        }

        bool declined = false;
        foreach (PendingTcoReset reset in _pendingTcoResets.Values)
        {
            if (ReferenceEquals(reset.Tco, tco)
                && ordinal < reset.ArgTemps.Length
                && !reset.PassThrough[ordinal]
                && !reset.RuntimeManagedArgResults[ordinal]
                && DefinitionOf(reset.ArgTemps[ordinal]) is IrInst.MakeClosure make
                && (!_runtimeManagedClosureNormalizerLabels.ContainsKey(make.FuncLabel) || _runTimeDecidedNormalizerLabels.Contains(make.FuncLabel)))
            {
                declined = true;
                break;
            }
        }

        bool stays = declined
            && !(Prune(parameterType) is TypeRef.TFun function
                && !ContainsUnresolvedLayoutType(function, [])
                && IsClosureDataAdmissible(function));
        if (stays)
        {
            _ = _declinedSuccessorLoops.Add(tco);
        }

        return stays;
    }

    // The loops whose rebuilt closure parameter lost its counted slot to a declined successor: the
    // result read out of that slot is an arena closure, so the function returns an arena result.
    private readonly HashSet<TcoContext> _declinedSuccessorLoops = new(ReferenceEqualityComparer.Instance);

    private bool ForgetCountedResultOfDeclinedSuccessorLoop(TcoContext? tco, int bodyTemp, TypeRef bodyType)
    {
        if (tco is null || !_declinedSuccessorLoops.Contains(tco) || Prune(bodyType) is not TypeRef.TFun)
        {
            return false;
        }
        _ = _tempOwnershipFacts.Remove(bodyTemp);
        return true;
    }

    // A loop with a counted closure slot beside a closure parameter kept in the arena
    // (`go(i - 1)(given (k) -> own(k) + t)(f)`): its back edge resets nothing and copies no
    // successor, so the counted slot may hold an arena closure and the parameter beside it a
    // closure an owned slot of the loop holds. A result read out of either was taken for a counted
    // one that needs nothing of the loop: the exit released every owned slot, and with them the
    // closure returned or what it captured. Known before the owned slots are released, the result
    // is handed over as that of a loop keeping all its closures in the arena
    // (GRC_NO_MIXEDCLOSURELOOPRESULT). Where every self-call brings a counted closure for each
    // counted slot (`go(i - 1)(g)(mk(xs))`), no slot holds an arena closure, and the result is the
    // counted one its caller releases.
    private void ForgetCountedResultOfMixedClosureLoop(TcoContext? tco, int bodyTemp, TypeRef bodyType)
    {
        if (tco is not null
            && Environment.GetEnvironmentVariable("GRC_NO_MIXEDCLOSURELOOPRESULT") is null
            && GeneralRcEnabled
            && Prune(bodyType) is TypeRef.TFun
            && _ownedClosureLoopParameters.ContainsKey(tco)
            && CountedClosureSlotMayHoldArenaClosure(tco))
        {
            _ = _tempOwnershipFacts.Remove(bodyTemp);
        }
    }

    private bool CountedClosureSlotMayHoldArenaClosure(TcoContext tco)
    {
        for (int ordinal = 0; ordinal < tco.ParamSlots.Count; ordinal++)
        {
            if (!tco.IsRuntimeManagedClosureSlot(tco.ParamSlots[ordinal]))
            {
                continue;
            }

            foreach (PendingTcoReset reset in _pendingTcoResets.Values)
            {
                if (ReferenceEquals(reset.Tco, tco)
                    && (ordinal >= reset.ArgTemps.Length
                        || (BackEdgeHasCountedClosureSlot(reset, ordinal)
                            && !reset.PassThrough[ordinal]
                            && !reset.RuntimeManagedArgResults[ordinal]
                            && DefinitionOf(reset.ArgTemps[ordinal]) is not (IrInst.RcDup { RuntimeManaged: true } or IrInst.MakeClosure { RuntimeManaged: true }))))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
