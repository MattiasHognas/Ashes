namespace Ashes.Semantics;

/// <summary>
/// The owners behind a loop's list or tuple of arena closures. A closure whose captures are of an
/// open type (a stage of a generic function over its `cases`) stays an arena value with no
/// normalizer: it borrows the call result it was made over, no back edge can release that result,
/// and the loop returns the closures without it. Such a loop keeps every iteration's result and
/// hands them to a caller that names it, as a loop over a non-regular type does
/// (GRC_NO_CLOSURELOOPKEPTOWNER).
/// </summary>
public sealed partial class Lowering
{
    private static bool ClosureLoopKeptOwnerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURELOOPKEPTOWNER") is null;

    // The keeps of earlier iterations' results emitted in a loop whose result type is not known yet,
    // each behind a constant switched on at the loop's return, or by a back edge
    // (Lowering.UnreleasedPredecessorKept.cs).
    private readonly List<ClosureLoopKeepGuard> _closureLoopKeepGuards = [];

    private sealed record ClosureLoopKeepGuard(List<IrInst> Body, TcoContext Loop, int GuardTemp, int OwnedSlot);

    // A list or tuple with a closure in sight; a closure result itself has a rule of its own.
    private bool HoldsClosuresInSight(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TList list => IsOrHoldsClosureInSight(list.Element),
            TypeRef.TTuple tuple => tuple.Elements.Any(IsOrHoldsClosureInSight),
            _ => false,
        };

    private bool IsOrHoldsClosureInSight(TypeRef type)
        => Prune(type) is TypeRef.TFun || HoldsClosuresInSight(type);

    // Before an owned slot's predecessor is stored again: whatever it still holds is kept, once the
    // loop is known to return closures over it.
    private void KeepUnreleasedPredecessorOfClosureLoop(int predecessorSlot, int ownedSlot, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (!ClosureLoopKeptOwnerEnabled
            || !KeptOwnerHandOverEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _tcoCtx is not { } tco
            || FunctionHandlesNonRegularValue(tco)
            || !IsGeneralRcValueType(pruned)
            || !tco.ParamTypes.Values.Any(parameter => Prune(parameter) is TypeRef.TVar || HoldsClosuresInSight(parameter)))
        {
            return;
        }

        string skipLabel = NewLabel("closure_loop_keep_off");
        int guardTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(guardTemp, 0));
        Emit(new IrInst.JumpIfFalse(guardTemp, skipLabel));
        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, predecessorSlot));
        KeepOwnerBehindArenaValue(heldTemp, pruned, heldTemp);
        _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { KeptOf = ownedSlot, HandedOwnersOf = -1 };
        _closureLoopKeepGuards.Add(new ClosureLoopKeepGuard(_inst, tco, guardTemp, ownedSlot));
        Emit(new IrInst.Label(skipLabel));
    }

    // Whether the return being lowered hands on owners behind closures: a loop's own call results,
    // or, in any function, owners it received itself. The keeps of the slots handed over are
    // switched on; the others stay dead.
    private bool HandsOwnersOnWithClosures(TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        if (!ClosureLoopKeptOwnerEnabled || !HoldsClosuresInSight(resultType))
        {
            return false;
        }

        if (!inLoop)
        {
            return kept.Exists(owned => owned.HandedOwnersOf >= 0);
        }

        foreach ((List<IrInst> body, _, int guardTemp, int ownedSlot) in _closureLoopKeepGuards.Where(guard => ReferenceEquals(guard.Body, _inst)))
        {
            int index = kept.Exists(owned => owned.Slot == ownedSlot)
                ? body.FindIndex(instruction => instruction is IrInst.LoadConstInt { Value: 0 } constant && constant.Target == guardTemp)
                : -1;
            if (index >= 0)
            {
                body[index] = ((IrInst.LoadConstInt)body[index]) with { Value = 1 };
            }
        }

        return true;
    }
}
