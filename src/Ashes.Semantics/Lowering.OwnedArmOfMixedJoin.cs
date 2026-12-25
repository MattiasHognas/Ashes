namespace Ashes.Semantics;

/// <summary>
/// A mixed join of a type with a function field that is used where it stands
/// (<c>show(if c then f(i) else app(f))</c>) rather than returned: one arm owns its cell, the other
/// does not, and no normalizer or arena copy exists for the type, so the join is no owned value and
/// its reader releases nothing. The owned arm's cell is kept in an owned slot, as a call's
/// handed-over result is, and released at the function's exit or the loop's back edge
/// (<c>GRC_NO_OWNEDARMOFMIXEDJOIN</c>). The join's value fills the slot, so the names bound to it
/// are the slot's names too.
/// </summary>
public sealed partial class Lowering
{
    private static bool OwnedArmOfMixedJoinEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDARMOFMIXEDJOIN") is null;

    private void KeepOwnedArmsOfMixedJoin(int resultTemp, IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        if (OwnedArmOfMixedJoinEnabled && GeneralRcEnabled && (RequestsClosureHolderResult(resultType) || JoinsClosureTuples(resultType) || JoinsClosureListVariants(resultType)))
        {
            KeepOwnedArms(resultTemp, arms, resultType);
        }

        BorrowCapturedArmsOfMixedJoin(resultTemp, arms, resultType);
    }

    // A variant over a list of closures has a counted copy but no arena one
    // (`let a = run(0)(3)(Hollow) in if k == 0 then Box([made(5)]) else a`): the value the call
    // answered is this function's, the one built in the other arm is not, and the reader or the
    // return, which retains the join's value for its caller, left the call's reference behind
    // (GRC_NO_CLOSURELISTVARIANTOFMIXEDJOIN).
    private bool JoinsClosureListVariants(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURELISTVARIANTOFMIXEDJOIN") is null
            && IsDeepCopiedOnlyCallResultAdt(resultType);

    // A tuple with a closure in it mixes too (`if c then run(make) else make(2)`): the tuple a named
    // function returned is this function's, the one an unknown closure made belongs to whoever keeps
    // its parts, and the join was read as borrowed, so a function returning it retained it once more
    // and left its own reference behind (GRC_NO_OWNEDTUPLEARMOFMIXEDJOIN).
    private bool JoinsClosureTuples(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDTUPLEARMOFMIXEDJOIN") is null
            && TakesFreshClosureTuple(resultType);

    // A closure join mixes the same way (`if c then mk(n) else over(g)(xs)`, or a match with an arm
    // calling a function beside arms of arena closures): the counted closure one arm's call returned
    // had no owner, since the join promises none, and leaked with what it captured. It is kept, and
    // handed to a caller asking for the closure when the function returns it. An arm counted at run
    // time (Lowering.RunTimeCountedArmClosures.cs) is no owned call result: it keeps its closure in a
    // slot of its own (GRC_NO_OWNEDCLOSUREARMOFMIXEDJOIN). An `if`
    // between two let names (`if c then f else g`) owns what its branches retained by rules of its own
    // (NoteOwnedClosureJoin): kept here too, that reference was released twice. No arm of such a join
    // is a call.
    private void KeepOwnedClosureArmsOfMixedJoin(int resultTemp, IReadOnlyList<JoinArm> arms, TypeRef resultType, Ashes.Frontend.Expr.If? branches = null)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEDCLOSUREARMOFMIXEDJOIN") is null
            && RequestsWholeClosureResult(resultType)
            && !ContainsUnresolvedLayoutType(Prune(resultType), [])
            && (branches is null || !IsJoinOfOwnedClosureBranches(branches, resultType)))
        {
            KeepOwnedArms(resultTemp, arms, resultType);
        }
    }

    private void KeepOwnedArms(int resultTemp, IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        // The branches of an element in front of a loop's own call own their values, and the cell takes
        // over whichever one ran.
        if (arms.Any(arm => arm.Body is { } body && YieldsSettledLoopHead(body)))
        {
            return;
        }

        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        List<IrInst.StoreLocal> retainedPatternStores = [.. reaching.Where(IsRetainedPatternArmReadByJoinOnly).Select(arm => arm.Store!)];
        List<IrInst.StoreLocal> ownedStores = reaching.Select(arm => arm.Store).OfType<IrInst.StoreLocal>().Where(store => IsOwnedArmReadByJoinOnly(store) || IsAdmittedCopyArmReadByJoinOnly(store, resultType) || IsBuiltTupleArmReadByJoinOnly(store, resultType) || retainedPatternStores.Contains(store)).ToList();
        if (ownedStores.Count == 0 || ownedStores.Count == reaching.Count)
        {
            return;
        }

        int armSlot = NewLocal();
        foreach (IrInst.StoreLocal store in ownedStores)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
            _inst.Insert(index + 1, new IrInst.StoreLocal(armSlot, store.Source));
            ShiftRecordedInstructionIndices(index, 1);
        }

        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, RequestsClosureHolderResult(resultType) || IsKeptClosureTuple(resultType) ? resultType : null);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        int armTemp = NewTemp();
        Emit(new IrInst.LoadLocal(armTemp, armSlot));
        Emit(new IrInst.StoreLocal(armSlot, zeroTemp));
        string notOwnedLabel = NewLabel("mixed_join_arm_not_owned");
        EmitSkipUnlessPresent(armTemp, notOwnedLabel);
        Emit(new IrInst.StoreLocal(ownedSlot, resultTemp));
        Emit(new IrInst.Label(notOwnedLabel));
        HandedOverClosureResults().Temps.Add(resultTemp);
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(resultType));
        NoteHandedOverClosureResultSlot(owned);
        if (Prune(resultType) is TypeRef.TFun)
        {
            _ = _mixedJoinOwnedClosureSlots.Add((_inst, ownedSlot));
        }

        NoteKeptClosureHolderResult(owned, resultTemp, resultType);
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(resultType), owned.Binders, ownedSlot);
    }
    // An arm answering a part of the value it matched (`match held with | Wrap(h, k) -> h | Bare(k)
    // -> Cell(..)`) retains the part for the join, since the matched value is released behind the
    // match. Beside an arm that stays in the arena the join is no owned value, so that reference was
    // nobody's: a return copying the result retained the part once more and the first reference
    // leaked with everything the part holds (GRC_NO_RETAINEDPATTERNARMOFMIXEDJOIN).
    private bool IsRetainedPatternArmReadByJoinOnly(JoinArm arm)
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDPATTERNARMOFMIXEDJOIN") is null
            && arm.Store is { } store
            && IsRetainedPatternOwnerArm(arm)
            && DefinitionOf(store.Source) is IrInst.RcDup
            && UseCountOfTemp(store.Source) == 1
            && _inst.Exists(instruction => ReferenceEquals(instruction, store));

    // A tuple an arm builds on the counted heap around a counted closure of its own
    // (`let f = counter(n) in (f, "s")`) is the function's as well, beside an arm whose tuple holds
    // a closure literal and stays in the arena (GRC_NO_BUILTTUPLEARMOFMIXEDJOIN).
    private bool IsBuiltTupleArmReadByJoinOnly(IrInst.StoreLocal store, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_BUILTTUPLEARMOFMIXEDJOIN") is null
            && JoinsClosureTuples(resultType)
            && IsFreshRuntimeManagedCell(store.Source, 0)
            && (UseCountOfTemp(store.Source) == 1 || IsCellWrittenAndStoredOnly(store.Source))
            && _inst.Exists(instruction => ReferenceEquals(instruction, store));

    // The tuple written as the arm itself (`else (counter(n), "s")`) reaches the join as the cell,
    // not as a read of a let's result: the writes of its own fields are no other readers
    // (GRC_NO_BUILTTUPLEARMFIELDWRITES).
    private bool IsCellWrittenAndStoredOnly(int cellTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_BUILTTUPLEARMFIELDWRITES") is null
            && DefinitionOf(cellTemp) is IrInst.Alloc { RuntimeManaged: true }
            && _inst.Count(instruction => instruction is not IrInst.CallResultCopyOutPending
                && !(instruction is IrInst.StoreMemOffset field && field.BasePtr == cellTemp && field.Source != cellTemp)
                && StateMachineTransform.GetUsedTemps(instruction).Contains(cellTemp)) == 1;

    // An arm whose value the function owns and only the join reads; one read elsewhere may already
    // have another owner.
    private bool IsOwnedArmReadByJoinOnly(IrInst.StoreLocal store)
        => ((EveryJoinedStoreIsAnOwnedCallResult(store.Source, 1) && UseCountOfTemp(store.Source) == 1)
                || IsBuiltClosureArmReadByJoinOnly(ValueBehindLetResults(store.Source)))
            && _inst.Exists(instruction => ReferenceEquals(instruction, store));

    // A closure an arm makes on the counted heap over a let of its own (`if c then st else (let s =
    // tx(i) in given (u) -> s)`) is the function's as a call's counted closure is: the next round took
    // a reference of its own to the join's value and the closure's first one was nobody's
    // (GRC_NO_BUILTCLOSUREARMOFMIXEDJOIN).
    private bool IsBuiltClosureArmReadByJoinOnly(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_BUILTCLOSUREARMOFMIXEDJOIN") is null
            && DefinitionOf(temp) is IrInst.MakeClosure { RuntimeManaged: true } definition
            && IsFreshOwningClosure(definition)
            && _inst.Count(instruction => instruction is not IrInst.CallResultCopyOutPending
                && !(instruction is IrInst.StoreMemOffset field && field.BasePtr == temp && field.Source != temp)
                && StateMachineTransform.GetUsedTemps(instruction).Contains(temp)) == 1;

    // An arm ending in a let whose end took a reference of its own to its closure, by a retain or a copy
    // (`if c then st else (let w = ls(i) in match w with | s :: _ -> (given (u) -> s) | [] -> st)`, the
    // list released with its let): the reference is the join's, on whichever way the let was left.
    // Beside an arm that owns nothing the join promised no owner, and the next round or the reader
    // left the closure behind with all it holds. A let's end taking over the closure one of its branches
    // made counts only where no mixed join of the body keeps one (GRC_NO_ADMITTEDCOPYARMOFMIXEDJOIN).
    private bool IsAdmittedCopyArmReadByJoinOnly(IrInst.StoreLocal store, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_ADMITTEDCOPYARMOFMIXEDJOIN") is null
            && Prune(resultType) is TypeRef.TFun
            && UseCountOfTemp(store.Source) == 1
            && OwnsReferenceOnEveryWay(store)
            && _inst.Exists(instruction => ReferenceEquals(instruction, store));

    // The value read back from the result of a further `let` around the closure's own (`else (let x =
    // f(i) in let s = f(x) in given (u) -> s)`), each result written once and read once: the closure
    // behind it, or the value itself (GRC_NO_LETBUILTCLOSUREARMOFMIXEDJOIN).
    private int ValueBehindLetResults(int temp)
    {
        for (int depth = 0; depth < 16 && Environment.GetEnvironmentVariable("GRC_NO_LETBUILTCLOSUREARMOFMIXEDJOIN") is null; depth++)
        {
            if (DefinitionOf(temp) is not IrInst.LoadLocal { Slot: int slot }
                || UseCountOfTemp(temp) != 1
                || !IsReadOnce(slot)
                || _generalRcOwnedSlots.Any(owned => owned.Slot == slot)
                || _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Take(2).ToList() is not [{ Source: int source }])
            {
                break;
            }

            temp = source;
        }

        return temp;
    }
}
