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
        int BackEdgeArgumentSlot,
        (TcoContext Loop, int Slot)? TcoArgumentDestination,
        (string Name, int Slot, int ResvStart, int ResvEnd)? AffineAppendContext,
        CallArgumentRetainFrame? RetainFrame);

    // The retains a call's argument takes are collected for a release behind the call, and the rules
    // for a cell a loop answers or hands on stand back while an argument is lowered, leaving the
    // cell to that release. A function lowered inside the argument (`f(let recursive walk .. in ..)`)
    // has other cells: the frame holds none of its retains, and with the rules standing back nobody
    // released them (GRC_NO_NESTEDBODYRETAINFRAME).
    private static bool NestedBodyRetainFrameCleared
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDBODYRETAINFRAME") is null;

    // The accumulator a self call's argument appends to is known by its name and its slot in the
    // function making the call. A type copy lowered inside that argument (`total(i - 1)(acc +
    // byteLength(said(w)(xs)("")))`, `said` appending to an `acc` of its own in the same slot) took it
    // for its own: the append consumed the reference its back edge released as well, and kept its
    // reservation in two slots of the other function (GRC_NO_FUNCTIONSCOPEDAPPEND).
    private static bool FunctionScopedAppendEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FUNCTIONSCOPEDAPPEND") is null;

    // The parameter a tail self call's argument becomes, likewise: a trait's method lowered at its first
    // use (`go(n - 1)(acc + length(say([..])))`) or a function literal in the argument builds nothing
    // the back edge copies. With the destination left standing, a list literal in its body
    // (`join("")(["q", names(xs)("")])`) left its fresh text to that copy, and nobody released it
    // (GRC_NO_NESTEDBODYDESTINATION).
    private static bool NestedBodyDestinationCleared
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDBODYDESTINATION") is null;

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
            _loweringTcoBackEdgeArgumentSlot,
            _tcoArgumentDestination,
            _affineAppendCtx,
            _callArgumentRetainFrame);
        _callArgumentRetainFrame = NestedBodyRetainFrameCleared ? null : _callArgumentRetainFrame;
        _tcoArgumentDestination = NestedBodyDestinationCleared ? null : _tcoArgumentDestination;
        _affineAppendCtx = FunctionScopedAppendEnabled ? null : _affineAppendCtx;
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
        _tcoArgumentDestination = saved.TcoArgumentDestination;
        _affineAppendCtx = saved.AffineAppendContext;
        _callArgumentRetainFrame = saved.RetainFrame;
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

    private void PutBackEnclosingBody(List<IrInst> instructions, Dictionary<int, LoweredTempOwnershipFact> tempFacts)
    {
        if (FunctionScopedStateEnabled)
        {
            _inst = instructions;
            _tempOwnershipFacts = tempFacts;
            return;
        }

        _inst.Clear();
        _inst.AddRange(instructions);
        RestoreTempOwnershipFacts(tempFacts);
    }
}
