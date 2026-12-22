using Ashes.Frontend;

namespace Ashes.Semantics;

// A constrained function read at its evidence and passed to a call whose result may hold it
// (`apply(clear)`, a stage of `apply f x = f(x)` keeping `f`) is a counted closure an owned slot of
// the reading function keeps. The call's result is an arena closure over that value with no
// normalizer for its capture (a capture of an open function type), so it can neither be copied onto
// the counted heap nor release what it captured: returned, it kept the slot's closure, its
// environment and its captures live on every call. The call is handed the closure's arena copy
// running the twin of its label (Lowering.ArenaClosureTwin.cs) instead, and the counted closure is
// released before the call, the slot cleared. A closure without a copy is passed as before, its
// slot still answering for it. Not in a loop body, where a copy per iteration would only grow the
// arena (GRC_NO_EVIDENCECLOSUREARGUMENTARENACOPY).
public sealed partial class Lowering
{
    private static bool EvidenceClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCECLOSUREARGUMENTARENACOPY") is null;

    private bool TryCopyEvidenceClosureArgument(int argumentTemp, TypeRef argumentType, TypeRef finalResultType, out int copiedTemp)
    {
        copiedTemp = argumentTemp;
        if (!EvidenceClosureArgumentArenaCopyEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _collectInferredTraitElaboration
            || _tcoCtx is not null
            || ResolveTypeDeep(argumentType) is not TypeRef.TFun function
            || Prune(finalResultType) is TypeRef.TVar
            || !ResultTypeMayHoldClosure(finalResultType, new HashSet<string>(StringComparer.Ordinal))
            || OwnedEvidenceClosureSlot(argumentTemp, out bool letBound) is not { } owned)
        {
            return false;
        }

        if (HasFreeTypeVariables(function))
        {
            _evidenceCaptureDispatcherTypes.Add(Pretty(function));
        }

        // A let bound to the read (`let c = clear in apply(c)`) may be read again: the slot keeps the
        // counted closure to its scope's end, and only the copy is passed.
        if (letBound)
        {
            copiedTemp = EmitSharedEvidenceClosureArenaCopy(owned, argumentTemp, function);
            return true;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, argumentTemp));
        string keptLabel = NewLabel("evidence_closure_argument_kept");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, argumentTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, keptLabel));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = EmitEvidenceClosureArenaCopy(owned, function, argumentTemp, zeroTemp);
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, keptLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.RcDrop(argumentTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        Emit(new IrInst.Label(keptLabel));
        copiedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copiedTemp, resultSlot));
        return true;
    }

    // The closures the evidence applications returned, by the owned slot keeping their counted form.
    private readonly Dictionary<GeneralRcOwnedSlot, int> _evidenceResultSourceTemps = new(ReferenceEqualityComparer.Instance);

    // The arena closure to pass for the slot's counted one, 0 when there is none: the arena closure
    // the slot's value was copied from, when it was copied here from one, and otherwise the copy
    // made by the dispatcher of its type.
    private int EmitEvidenceClosureArenaCopy(GeneralRcOwnedSlot owned, TypeRef.TFun function, int argumentTemp, int zeroTemp)
    {
        if (!_evidenceResultCopyFlagSlots.TryGetValue(owned, out int flagSlot)
            || !_evidenceResultSourceTemps.TryGetValue(owned, out int sourceTemp))
        {
            return EmitClosureDispatcherCopy(function, argumentTemp, zeroTemp);
        }

        int copySlot = NewLocal();
        string dispatchLabel = NewLabel("evidence_closure_argument_dispatch");
        string doneLabel = NewLabel("evidence_closure_argument_copied");
        int copiedHereTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copiedHereTemp, flagSlot));
        Emit(new IrInst.JumpIfFalse(copiedHereTemp, dispatchLabel));
        int sourceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(sourceCountedTemp, sourceTemp));
        int sourceInArenaTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sourceInArenaTemp, sourceCountedTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(sourceInArenaTemp, dispatchLabel));
        Emit(new IrInst.StoreLocal(copySlot, sourceTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(dispatchLabel));
        Emit(new IrInst.StoreLocal(copySlot, EmitClosureDispatcherCopy(function, argumentTemp, zeroTemp)));
        Emit(new IrInst.Label(doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, copySlot));
        return copyTemp;
    }

    private int EmitClosureDispatcherCopy(TypeRef.TFun function, int closureTemp, int zeroTemp)
    {
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(function), zeroTemp, closureTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        return copyTemp;
    }

    // The owned slot of the evidence read that made the argument, outside any loop.
    private GeneralRcOwnedSlot? OwnedEvidenceClosureSlot(int argumentTemp, out bool letBound)
    {
        letBound = false;
        int source = DefinitionOf(argumentTemp) is IrInst.Borrow borrow ? borrow.SourceTemp : argumentTemp;
        if (DefinitionOf(source) is not IrInst.LoadLocal { Slot: int slot })
        {
            return null;
        }

        List<GeneralRcOwnedSlot> reads = [.. _generalRcOwnedSlots.Where(owned => !owned.Predecessor
            && owned.Loop is null
            && _evidenceResultSourceTemps.ContainsKey(owned))];
        if (reads.Find(owned => owned.Slot == slot) is { } read)
        {
            return read;
        }

        letBound = true;
        return reads.Find(owned => IsCopyOfSlot(slot, owned.Slot));
    }

    private const string SharedEvidenceClosureCopyDoneLabel = "evidence_closure_let_argument_copied";

    // The slots holding what such a call is passed for a let's closure: an arena copy or a reference
    // of its own, never the owned slot's reference, so a result built from it does not reach the
    // owned slot. Read off the function's instructions, as the arena-demoted slots are.
    private IEnumerable<int> SharedEvidenceClosureCopySlots()
    {
        for (int i = 0; i + 1 < _inst.Count; i++)
        {
            if (_inst[i] is IrInst.StoreLocal store
                && _inst[i + 1] is IrInst.Jump jump
                && jump.Target.StartsWith(SharedEvidenceClosureCopyDoneLabel, StringComparison.Ordinal))
            {
                yield return store.Slot;
            }
        }
    }

    // The copy of a closure its slot goes on holding; without one, the closure with a reference of
    // its own, so the slot's release never answers for the value passed.
    private int EmitSharedEvidenceClosureArenaCopy(GeneralRcOwnedSlot owned, int argumentTemp, TypeRef.TFun function)
    {
        int resultSlot = NewLocal(); string keptLabel = NewLabel("evidence_closure_let_argument_kept");
        string doneLabel = NewLabel(SharedEvidenceClosureCopyDoneLabel);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = EmitEvidenceClosureArenaCopy(owned, function, argumentTemp, zeroTemp);
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, keptLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keptLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, argumentTemp, RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(resultSlot, retainedTemp));
        Emit(new IrInst.Label(doneLabel));
        int passedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(passedTemp, resultSlot));
        return passedTemp;
    }
}
