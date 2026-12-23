using Ashes.Frontend;

namespace Ashes.Semantics;

// A let's value passed to a call whose escaping result may hold a closure of a declined type
// (`let ys = "a" :: big in let f = delayFirst(ys) in (n, f)`). The arena closure reads the value and
// outlives the let, so the call was handed an arena copy of it: a value of one new cell over a long
// list the caller keeps was copied whole at every call. The call is handed the value itself, and the
// function takes a reference of its own, kept behind the call's result like the owners a callee hands
// over: released at the return, or at the back edge of a loop that hands nothing of a round on,
// and handed to a caller that asks with a result that reaches it. The let keeps its own release:
// the closure borrows the reference taken here. A value in the arena is passed as it is
// (GRC_NO_REFERENCEBEHINDCLOSURECALL).
public sealed partial class Lowering
{
    private static bool ReferenceBehindClosureCallEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_REFERENCEBEHINDCLOSURECALL") is null;

    private sealed record ReferenceBehindCall(List<IrInst> Body, Expr Argument, int ArgumentTemp, IrInst Taken, int Slot, TypeRef Type)
    {
        public int ResultTemp { get; set; } = -1;
    }

    private readonly List<ReferenceBehindCall> _referencesBehindCalls = [];

    private bool TryTakeReferenceBehindClosureCall(Expr argument, int argumentTemp, TypeRef type)
    {
        if (!ReferenceBehindClosureCallEnabled
            || !UnifiedKeptOwnersEnabled
            || !KeptOwnerHandOverEnabled
            || !GeneralRcEnabled
            || type is not (TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TStr)
            || HasFreeTypeVariables(type)
            || ContainsUnresolvedLayoutType(type, []))
        {
            return false;
        }

        int slot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(slot, zeroTemp));
        string arenaLabel = NewLabel("closure_call_argument_in_arena");
        EmitSkipUnlessReferenceCounted(argumentTemp, arenaLabel);
        int takenTemp = NewTemp();
        IrInst.RcDup taken = new(takenTemp, argumentTemp, RuntimeManaged: true);
        Emit(taken);
        Emit(new IrInst.StoreLocal(slot, takenTemp));
        Emit(new IrInst.Label(arenaLabel));
        _arenaCopiedClosureArguments.Add(argument);
        _referencesBehindCalls.Add(new ReferenceBehindCall(_inst, argument, argumentTemp, taken, slot, type));
        return true;
    }

    // The call's result as its last application produced it: what the references are kept behind.
    // The applications of the argument reach only the reference, not the let's own slot.
    private void NoteResultOfReferencesBehindCall(int resultTemp)
    {
        if (_finishingCall is not { } call)
        {
            return;
        }

        List<Expr> arguments = [];
        _ = CollectCallArgs(call, arguments);
        NoteResultOfReferencesBehindCall(arguments, resultTemp);
    }

    private void NoteResultOfReferencesBehindCall(IReadOnlyList<Expr> arguments, int resultTemp)
    {
        foreach (ReferenceBehindCall entry in _referencesBehindCalls.Where(entry => ReferenceEquals(entry.Body, _inst) && arguments.Any(argument => ReferenceEquals(argument, entry.Argument))))
        {
            entry.ResultTemp = resultTemp;
            for (int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, entry.Taken)) + 1; index < _inst.Count; index++)
            {
                if (_inst[index] is IrInst.CallClosure application && IsPassedOn(application.ArgTemp, entry.ArgumentTemp, 0))
                {
                    _resultIndependentArgumentCalls.Add(application);
                }
            }
        }
    }

    // Whether the temp is the argument, through a borrow, a retain or a slot it was stored in.
    private bool IsPassedOn(int temp, int argumentTemp, int depth)
        => temp == argumentTemp
            || (depth < 8 && DefinitionOf(temp) switch
            {
                IrInst.Borrow borrow => IsPassedOn(borrow.SourceTemp, argumentTemp, depth + 1),
                IrInst.RcDup retain => IsPassedOn(retain.SourceTemp, argumentTemp, depth + 1),
                IrInst.LoadLocal load => _inst.OfType<IrInst.StoreLocal>().Any(store => store.Slot == load.Slot && IsPassedOn(store.Source, argumentTemp, depth + 1)),
                _ => false,
            });

    private void KeepReferencesBehindFinishedCall()
    {
        foreach (ReferenceBehindCall entry in _referencesBehindCalls.Where(entry => entry.ResultTemp >= 0 && ReferenceEquals(entry.Body, _inst)).ToList())
        {
            _ = _referencesBehindCalls.Remove(entry);
            int takenTemp = NewTemp();
            Emit(new IrInst.LoadLocal(takenTemp, entry.Slot));
            KeepOwnerBehindCallResult(takenTemp, entry.Type, entry.ResultTemp);
        }
    }

    // An owner a finished call's result may read, released with the round in a loop that hands
    // nothing of it on.
    private void KeepOwnerBehindCallResult(int ownerTemp, TypeRef ownerType, int resultTemp)
    {
        KeepOwnerBehindArenaValue(ownerTemp, ownerType, resultTemp);
        if (!LoopHandsOnOnlySelfOwningValues())
        {
            return;
        }

        GeneralRcOwnedSlot kept = _generalRcOwnedSlots[^1];
        _generalRcOwnedSlots.RemoveAt(_generalRcOwnedSlots.Count - 1);
        _ = RegisterGeneralRcOwnedSlot(kept.Slot, kept.Type);
        _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { HandedOwnersOf = kept.HandedOwnersOf };
    }
}
