using Ashes.Frontend;

namespace Ashes.Semantics;

// State numbered by the function being lowered (its slots, its temps, the identity of its
// instruction list) and set aside while another function is lowered in the middle of it: a lambda, a
// specialization or a type copy made on demand, a coroutine body, a synthesized dropper or copier.
// Those number their own slots and temps from zero, so whatever state they shared with the enclosing
// function described the wrong values in both directions: a nested function's local counted as a read
// of the enclosing arm's binder in the same slot and let the arm overwrite a field still to be read
// (GRC_NO_FUNCTIONSCOPEDSTATE).
public sealed partial class Lowering
{
    private static bool FunctionScopedStateEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FUNCTIONSCOPEDSTATE") is null;

    private sealed record FunctionScopedState(
        Dictionary<int, Dictionary<int, (int Slot, int TotalRefs)>> ReuseTokenFieldBindings,
        Dictionary<int, int> ReuseBindingSeenBySlot,
        Dictionary<int, string> ReuseTrackedSlotNames,
        Dictionary<int, TypeRef> ElementEvidenceClosureResults,
        Dictionary<int, TypeRef> UnaskedEvidenceThunkElements,
        bool ElementEvidenceArenaCell,
        int BackEdgeArgumentSlot);

    private FunctionScopedState? EnterFunctionScopedState()
    {
        if (!FunctionScopedStateEnabled)
        {
            return null;
        }

        FunctionScopedState saved = new(
            _reuseTokenFieldBindings,
            _reuseBindingSeenBySlot,
            _reuseTrackedSlotNames,
            _elementEvidenceClosureResults,
            _unaskedEvidenceThunkElements,
            _elementEvidenceArenaCell,
            _loweringTcoBackEdgeArgumentSlot);
        _reuseTokenFieldBindings = [];
        _reuseBindingSeenBySlot = [];
        _reuseTrackedSlotNames = [];
        _elementEvidenceClosureResults = [];
        _unaskedEvidenceThunkElements = [];
        _elementEvidenceArenaCell = false;
        _loweringTcoBackEdgeArgumentSlot = -1;
        return saved;
    }

    private void LeaveFunctionScopedState(FunctionScopedState? saved)
    {
        if (saved is null)
        {
            return;
        }

        _reuseTokenFieldBindings = saved.ReuseTokenFieldBindings;
        _reuseBindingSeenBySlot = saved.ReuseBindingSeenBySlot;
        _reuseTrackedSlotNames = saved.ReuseTrackedSlotNames;
        _elementEvidenceClosureResults = saved.ElementEvidenceClosureResults;
        _unaskedEvidenceThunkElements = saved.UnaskedEvidenceThunkElements;
        _elementEvidenceArenaCell = saved.ElementEvidenceArenaCell;
        _loweringTcoBackEdgeArgumentSlot = saved.BackEdgeArgumentSlot;
    }

    // Sets the instruction list and the temp ownership table aside for a body emitted in isolation.
    // Many notes are kept by the identity of one or the other, so the body gets objects of its own:
    // in the enclosing function's, emptied, it read and wrote the enclosing function's notes.
    private (List<IrInst> Instructions, Dictionary<int, LoweredTempOwnershipFact> TempFacts) TakeEnclosingBody()
    {
        if (FunctionScopedStateEnabled)
        {
            (List<IrInst>, Dictionary<int, LoweredTempOwnershipFact>) taken = (_inst, _tempOwnershipFacts);
            _inst = [];
            _tempOwnershipFacts = [];
            return taken;
        }

        (List<IrInst>, Dictionary<int, LoweredTempOwnershipFact>) copied = ([.. _inst], SnapshotTempOwnershipFacts());
        _inst.Clear();
        _tempOwnershipFacts.Clear();
        return copied;
    }

    // The function made of the body has a list of its own. What is left of the body is only the
    // identity many notes are kept by, for as long as the lowering lives, so its contents go.
    private void EmptyFinishedBody(List<IrInst> enclosingInstructions, Dictionary<int, LoweredTempOwnershipFact> enclosingTempFacts)
    {
        if (!ReferenceEquals(_inst, enclosingInstructions))
        {
            _inst.Clear();
            _inst.TrimExcess();
        }

        if (!ReferenceEquals(_tempOwnershipFacts, enclosingTempFacts))
        {
            _tempOwnershipFacts.Clear();
            _tempOwnershipFacts.TrimExcess();
        }
    }

    private void PutBackEnclosingBody(List<IrInst> instructions, Dictionary<int, LoweredTempOwnershipFact> tempFacts)
    {
        if (FunctionScopedStateEnabled)
        {
            EmptyFinishedBody(instructions, tempFacts);
            _inst = instructions;
            _tempOwnershipFacts = tempFacts;
            return;
        }

        _inst.Clear();
        _inst.AddRange(instructions);
        RestoreTempOwnershipFacts(tempFacts);
    }
}
