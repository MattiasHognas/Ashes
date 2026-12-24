namespace Ashes.Semantics;

/// <summary>
/// The closure a call answered to a loop that chains its closures in the arena
/// (<c>let p = pair(f)(mk(1)) in go(i - 1)(given (x) -> both(p)(x))</c>, the closures' type declined).
/// No back edge proves an earlier round's closure out of the chain's reach, so the next round's
/// answer overwrote the slot that owned it. Such a closure is a link as a parked argument is
/// (Lowering.ParkedClosureLinks.cs): moved onto a list beside the loop, one cell for each closure a
/// back edge left, and settled at the return with the two still in their slots.
/// <para>
/// Only where the loop answers a closure and every state that may hold one is a closure itself: a
/// cell of a list or a tuple takes the reference of a closure put into it by rules of its own, which
/// leave the slot as it was. The loop's types are open while its body is lowered, so the code moving
/// the link stands behind a constant switched on at the return
/// (<c>GRC_NO_OVERWRITTENCLOSURERESULTLINK</c>).
/// </para>
/// </summary>
public sealed partial class Lowering
{
    // The constant before the code moving each such link.
    private readonly Dictionary<GeneralRcOwnedSlot, int> _closureResultLinkGuards = new(ReferenceEqualityComparer.Instance);
    private int _pendingClosureResultLinkGuard = -1;

    private void KeepOverwrittenClosureResult(int predecessorSlot)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OVERWRITTENCLOSURERESULTLINK") is not null)
        {
            return;
        }

        string skipLabel = NewLabel("closure_result_link_off");
        int guardTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(guardTemp, 0));
        Emit(new IrInst.JumpIfFalse(guardTemp, skipLabel));
        KeepUnreleasedParkedClosureLink(predecessorSlot);
        Emit(new IrInst.Label(skipLabel));
        _pendingClosureResultLinkGuard = guardTemp;
    }

    private void RegisterClosureResultPredecessor(int predecessorSlot, GeneralRcOwnedSlot owned)
    {
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, owned.Type, owned.Binders, owned.Slot);
        if (predecessorSlot >= 0 && _pendingClosureResultLinkGuard >= 0)
        {
            _closureResultLinkGuards[_generalRcOwnedSlots[^1]] = _pendingClosureResultLinkGuard;
            NoteParkedClosureLinkSlot(_generalRcOwnedSlots[^1]);
        }

        _pendingClosureResultLinkGuard = -1;
    }

    // At the return, before the links are settled: the loop's types are known. One pass over the
    // body for all of its links.
    private void DecideClosureResultLinks(TypeRef resultType)
    {
        HashSet<int> guards = [];
        HashSet<int> unused = [];
        foreach (GeneralRcOwnedSlot predecessor in _generalRcOwnedSlots)
        {
            if (!_closureResultLinkGuards.Remove(predecessor, out int guardTemp))
            {
                continue;
            }

            if (Prune(resultType) is TypeRef.TFun && predecessor.Loop is { } loop && HoldsClosuresBareAlone(loop))
            {
                guards.Add(guardTemp);
            }
            else
            {
                unused.Add(guardTemp);
                _ = _parkedClosureLinkSlots.Remove(predecessor);
            }
        }

        for (int index = 0; guards.Count + unused.Count > 0 && index < _inst.Count; index++)
        {
            if (_inst[index] is not IrInst.LoadConstInt { Value: 0 } constant)
            {
                continue;
            }

            if (guards.Remove(constant.Target))
            {
                _inst[index] = constant with { Value = 1 };
            }
            else if (unused.Remove(constant.Target))
            {
                index = ClearUnusedClosureResultLink(index + 1);
            }
        }
    }

    // A move that is not made must not stand in the body either: its stores of the closure's slot
    // are read as one more holder, and the reference a cell handed to the closure's function took was
    // left to it. Constants take the instructions' places, so that no position in the body changes.
    // Answers the position of the last one replaced.
    private int ClearUnusedClosureResultLink(int start)
    {
        string skipLabel = ((IrInst.JumpIfFalse)_inst[start]).Target;
        for (int index = start; ; index++)
        {
            bool last = _inst[index] is IrInst.Label label && string.Equals(label.Name, skipLabel, StringComparison.Ordinal);
            _inst[index] = new IrInst.LoadConstInt(NewTemp(), 0);
            if (last)
            {
                return index;
            }
        }
    }

    private bool HoldsClosuresBareAlone(TcoContext loop)
        => loop.ParamTypes.Values.All(type => Prune(type) is TypeRef.TFun || !TypeMayHoldClosure(Prune(type)));
}
