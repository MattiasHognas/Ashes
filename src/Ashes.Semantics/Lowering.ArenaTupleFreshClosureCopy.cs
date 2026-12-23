using Ashes.Frontend;

namespace Ashes.Semantics;

// A tuple literal holding a closure of a function type the closure data gate declines stays in the
// arena, and an arena tuple releases nothing it holds. A counted closure a call produced right there
// (`(mk(n), given (u) -> "M")`, mk returning a closure on the counted heap) had the tuple as its only
// holder: the closure, its environment and every counted value it captured leaked once per tuple.
// The tuple now stores the closure's arena copy, running the twin of its label
// (Lowering.ArenaClosureTwin.cs) and made in the tuple's own arena window, and the counted closure is
// released at once. A closure whose label has no copy is stored as before
// (GRC_NO_ARENATUPLEFRESHCLOSURECOPY).
public sealed partial class Lowering
{
    private static bool ArenaTupleFreshClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLEFRESHCLOSURECOPY") is null;

    // A tuple that transfers its counted children out of the scope that built it (a function's result, a
    // cell consed onto a loop accumulator) hands them to a receiver, but no receiver releases a
    // closure of a declined type, so such a tuple stores the arena copy as any other does. The copy
    // is made right before the tuple and lives as long as it (GRC_NO_TRANSFERREDTUPLEFRESHCLOSURECOPY).
    private static bool TransferredTupleFreshClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TRANSFERREDTUPLEFRESHCLOSURECOPY") is null;

    private void CopyFreshClosuresIntoArenaTuple(IReadOnlyList<Expr> sources, List<LoweredValue> elements, bool runtimeManaged, LoweredValueRequest elementRequest)
    {
        if (runtimeManaged
            || (elementRequest.TransfersRuntimeManagedChildren && !TransferredTupleFreshClosureCopyEnabled)
            || !ArenaTupleFreshClosureCopyEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _collectInferredTraitElaboration
            || _closureLabelFacts is null)
        {
            return;
        }

        for (int i = 0; i < elements.Count; i++)
        {
            elements[i] = IsDeclinedFreshClosureElement(elements[i]) is { } function
                ? CreateLoweredValue(EmitFreshClosureArenaCopy(elements[i].Temp, function), elements[i].Type)
                : SettleInlineClosureHandOver(sources[i], elements[i]);
        }
    }

    private TypeRef.TFun? IsDeclinedFreshClosureElement(LoweredValue element)
        => IsNewlyProducedRcTemp(element.Temp)
            && ResolveTypeDeep(element.Type) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && !ContainsUnresolvedLayoutType(function, [])
            && !IsClosureTypeAdmitted(function)
                ? function
                : null;

    // The arena copy of a counted closure, the counted original released; the closure itself when
    // it is not counted or its label has no copy. A demoted copy is made through a slot the result
    // reach walk does not follow (ArenaDemotedSlots), as an arena aggregate's element is.
    private int EmitFreshClosureArenaCopy(int closureTemp, TypeRef.TFun function, bool demoted = false)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, closureTemp));
        string doneLabel = NewLabel(demoted ? "rc_arena_demote_done" : "arena_tuple_fresh_closure_kept");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, closureTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(function), zeroTemp, closureTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        string uncopiedLabel = UnifiedKeptOwnersEnabled ? NewLabel("arena_holder_closure_uncopied") : doneLabel;
        Emit(new IrInst.JumpIfFalse(copiedTemp, uncopiedLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        TakeClosureFromHandedOverResultSlot(closureTemp);
        Emit(new IrInst.RcDrop(closureTemp, "Function", RuntimeManaged: true));
        int resultTemp = NewTemp();
        KeepUncopiedClosureBehindArenaHolder(closureTemp, function, resultTemp, uncopiedLabel, doneLabel);
        Emit(new IrInst.Label(doneLabel));
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }
}
