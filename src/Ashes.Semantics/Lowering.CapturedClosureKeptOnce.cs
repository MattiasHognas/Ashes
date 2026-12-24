using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A counted closure a function captured, handed to a call whose arena result may hold it
/// (<c>keep(i - 1)(pick(i)(shared)(b) :: acc)</c> beside a stored declining thunk, where <c>pick</c>
/// answers a pair of its closures). The call got an arena copy of it, with a copy of all its
/// environment holds: one a round of a loop, each kept as long as the accumulator, where the results
/// could share the one closure. The capture is the same closure in every round, so one reference,
/// taken when the first round hands it out, keeps it for them all. It goes onto an owner list as any
/// owner behind an arena value does, released when the function returns or handed on with a result
/// that holds the closure (<c>GRC_NO_CAPTUREDCLOSUREKEPTONCE</c> copies it every time).
/// </summary>
public sealed partial class Lowering
{
    private bool TryKeepCapturedClosureOnce(int closureTemp, TypeRef closureType, int holderTemp, int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDCLOSUREKEPTONCE") is not null
            || Environment.GetEnvironmentVariable("GRC_NO_DEMOTEDCLOSUREKEPTOWNER") is not null
            || !UnifiedKeptOwnersEnabled
            || !GeneralRcEnabled
            || holderTemp < 0
            || _inCoroutineBody
            || !IsReadOfFunctionCapture(closureTemp))
        {
            return false;
        }

        int slot = NewLocal();
        int keptSlot = NewLocal();
        string doneLabel = NewLabel("rc_arena_closure_demote_done");
        string pushLabel = NewLabel("captured_closure_not_kept_yet");
        Emit(new IrInst.StoreLocal(slot, closureTemp));
        EmitSkipUnlessReferenceCounted(closureTemp, doneLabel);

        // The list holds this one closure or nothing: where it is not empty it keeps it already.
        int keptTemp = NewTemp();
        Emit(new IrInst.LoadLocal(keptTemp, keptSlot));
        EmitSkipUnlessPresent(keptTemp, pushLabel);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(pushLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, closureTemp, RuntimeManaged: true));
        EmitParkClosureReference(retainedTemp, keptSlot);
        Emit(new IrInst.Label(doneLabel));
        Emit(new IrInst.LoadLocal(resultTemp, slot));
        NoteRoundParkList(keptSlot, closureType);
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            keptSlot, new TypeRef.TList(closureType), Loop: null, Branches: [], HandedOwnersOf: holderTemp));
        return true;
    }

    // `boxes(i - 1)(Box(names)(shared) :: acc)` with the accumulator in the arena (a stored thunk's
    // label declines every function type): the cell, or the constructor or tuple in it, took a
    // reference to the captured closure, and no arena cell releases one. The first round's reference
    // goes onto the list kept for them all, each later one is given back
    // (GRC_NO_CAPTUREDCLOSUREOFLOOPCELL).
    private LoweredValue KeepCapturedClosuresOfLoopCell(Expr.Cons cons, LoweredValue head, LoweredValueRequest request, bool lateDuplicate)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDCLOSUREOFLOOPCELL") is null
            && UnifiedKeptOwnersEnabled
            && !lateDuplicate
            && LowersLoopAccumulator()
            && !IsBackEdgeCopiedCell(cons)
            && !(request.EmitsRuntime(LoweredValueRuntimeRepresentation.List) && IsRuntimeManageableListElement(head.Type, head.Temp)))
        {
            KeepCapturedClosuresOfArenaValue(head.Temp, Prune(head.Type), head.Temp);
        }

        return head;
    }

    // The same for a successor that replaces the parameter (`loop(i + 1)(Box(names)(shared))`, or
    // `[shared]`), once every successor is lowered. A type the contract admits may still be counted,
    // and the back edge then settles the cell's references, so only a declined one is looked at.
    private void KeepCapturedClosuresOfArenaSuccessors(TcoContext tco, (int[] Temps, TypeRef[] Types) successors)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDCLOSUREOFLOOPCELL") is not null
            || !GeneralRcEnabled
            || !UnifiedKeptOwnersEnabled
            || _inCoroutineBody)
        {
            return;
        }

        for (int index = 0; index < successors.Temps.Length && index < tco.ParamSlots.Count; index++)
        {
            TypeRef type = Prune(successors.Types[index]);
            if (type is not TypeRef.TFun && !tco.IsRuntimeManagedSlot(tco.ParamSlots[index]) && !IsGeneralRcAdmissible(type))
            {
                KeepCapturedClosuresOfArenaValue(successors.Temps[index], type, successors.Temps[index]);
            }
        }
    }

    private void KeepCapturedClosuresOfArenaValue(int temp, TypeRef type, int holderTemp)
    {
        IReadOnlyList<TypeRef> fieldTypes;
        switch (DefinitionOf(temp))
        {
            case IrInst.RcDup { RuntimeManaged: true } retain when type is TypeRef.TFun
                && IsReadOfFunctionCapture(retain.SourceTemp)
                && !IsFreshHeadOwnedBySlot(temp)
                && !StoredIntoOwnedSlot(temp):
                KeepFirstReferenceToCapturedClosure(temp, type, holderTemp);
                return;
            case IrInst.Alloc { RuntimeManaged: false } when type is TypeRef.TList list:
                fieldTypes = [list.Element, list];
                break;
            case IrInst.Alloc { RuntimeManaged: false } when type is TypeRef.TTuple tuple:
                fieldTypes = tuple.Elements;
                break;
            case IrInst.AllocAdt { RuntimeManaged: false, FieldCount: > 0 } allocation when type is TypeRef.TNamedType named
                && named.Symbol.Constructors.FirstOrDefault(constructor => GetConstructorTag(constructor) == allocation.Tag) is { } built
                && built.Arity == allocation.FieldCount:
                fieldTypes = [.. Enumerable.Range(0, built.Arity).Select(index => InstantiateConstructorParameterType(built, index, named))];
                break;
            default:
                return;
        }

        foreach ((int source, int index) in FieldsStoredInto(temp).Where(field => field.Index < fieldTypes.Count))
        {
            KeepCapturedClosuresOfArenaValue(source, Prune(fieldTypes[index]), holderTemp);
        }
    }

    private void KeepFirstReferenceToCapturedClosure(int retainedTemp, TypeRef closureType, int holderTemp)
    {
        ForgetCallArgumentArenaRetain(retainedTemp);
        int keptSlot = NewLocal();
        string doneLabel = NewLabel("captured_closure_of_loop_cell_kept");
        string pushLabel = NewLabel("captured_closure_not_kept_yet");
        EmitSkipUnlessReferenceCounted(retainedTemp, doneLabel);
        int keptTemp = NewTemp();
        Emit(new IrInst.LoadLocal(keptTemp, keptSlot));
        EmitSkipUnlessPresent(keptTemp, pushLabel);
        Emit(new IrInst.RcDrop(retainedTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(pushLabel));
        EmitParkClosureReference(retainedTemp, keptSlot);
        Emit(new IrInst.Label(doneLabel));
        NoteFreshHeadOwnedBySlot(retainedTemp);

        // One cell at most, for every round: no back edge cuts it.
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            keptSlot, new TypeRef.TList(closureType), Loop: null, Branches: [], HandedOwnersOf: holderTemp));
    }

    // A word of the running function's own environment, which no instruction replaces.
    private bool IsReadOfFunctionCapture(int temp)
        => DefinitionOf(temp) switch
        {
            IrInst.LoadEnv => true,
            IrInst.Borrow borrow => IsReadOfFunctionCapture(borrow.SourceTemp),
            _ => false,
        };
}
