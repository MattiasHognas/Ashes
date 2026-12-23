using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A call's counted result passed straight on to a curry stage whose result a let binds
/// (`let f = emitAdd(name)(rtOf(runtime)) in f(1)`): the stage keeps the argument in an arena
/// environment and takes no reference of its own, and the result of the call had no owner in the
/// caller, so its one reference outlived the program. The argument is kept in a slot owned by the
/// let's scope, as `let r = rtOf(runtime) in let f = emitAdd(name)(r) in ..` keeps it, and released
/// when that scope ends (GRC_NO_CURRYSTAGECALLRESULTOWNER). Kept unreleased, as that let owner is,
/// when the let's result may hold the stage's arena closure, and given no owner when the let's body
/// hands the stage result to the loop's next iteration (the let owner frees it there too early).
/// </summary>
public sealed partial class Lowering
{
    private static bool CurryStageCallResultOwnerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CURRYSTAGECALLRESULTOWNER") is null;

    // Temps and slots are numbered per function: an owner is only ever matched in the function it
    // was noted in, the instruction list it loaded its argument into.
    private readonly record struct CurryStageArgumentOwner(
        int ArgumentTemp,
        int Slot,
        TypeRef Type,
        List<IrInst> Frame,
        IrInst Load);

    private readonly List<CurryStageArgumentOwner> _curryStageArgumentOwners = [];

    private int _curryStageArgumentOwnerCount;

    // Before the stage call: an unowned counted call result, passed borrowed and as it is, whose
    // whole call is still a function is stored in a slot of its own and the call reads it from there,
    // as it reads a let-bound argument; a let binding that call's result becomes the slot's owner.
    private int OwnCurryStageCallResultArgument(
        Expr argument,
        (int Original, int Passed) argumentTemps,
        TypeRef argumentType,
        bool freshBorrowed,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!CurryStageCallResultOwnerEnabled
            || !freshBorrowed
            || !GeneralRcEnabled
            || argumentTemps.Original != argumentTemps.Passed
            || _appliedCallFinalResultType is null
            || Prune(_appliedCallFinalResultType) is not TypeRef.TFun
            || !IsUnownedShallowCallResultArgument(argument, argumentTemps.Original, argumentType)
            || consumedRuntimeArguments.Exists(consumed => consumed.Temp == argumentTemps.Original))
        {
            return argumentTemps.Passed;
        }

        if (CopyResultStageArgumentIntoArena(argumentTemps.Original, argumentType) is int arenaCopy and >= 0)
        {
            return arenaCopy;
        }

        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, argumentTemps.Original));
        int loaded = NewTemp();
        Emit(new IrInst.LoadLocal(loaded, slot));
        _curryStageArgumentOwners.Add(new CurryStageArgumentOwner(loaded, slot, Prune(argumentType), _inst, _inst[^1]));
        return loaded;
    }

    // The owner was noted in the function being lowered, and its load is still there (a discarded
    // specialization body removes its instructions and reuses their temp numbers).
    private bool IsCurryStageArgumentOwnerOfThisFrame(CurryStageArgumentOwner owner)
    {
        if (!ReferenceEquals(owner.Frame, _inst))
        {
            return false;
        }

        for (int index = _inst.Count - 1; index >= 0; index--)
        {
            if (ReferenceEquals(_inst[index], owner.Load))
            {
                return true;
            }
        }

        return false;
    }

    private int BeginCurryStageArgumentOwners() => _curryStageArgumentOwners.Count;

    private readonly Dictionary<Expr.Let, List<string>> _curryStageArgumentOwnerNames =
        new(ReferenceEqualityComparer.Instance);

    // The let's own owner first, so its value is released before the argument it borrows.
    private bool TrackLetAndCurryStageArgumentOwnership(
        Expr.Let let,
        int slot,
        (int ValueTemp, TypeRef ValueType) value,
        int firstCurryStageArgumentOwner)
    {
        NoteBytelessLetValue(let, value.ValueTemp, value.ValueType);
        bool transfersOwnedResult = TrackLetOwnership(let, slot, value.ValueTemp, value.ValueType);
        NoteReusedResourceValue(let.Name, let.Body);
        TakeLetOwnedClosureFromHandedOverResultSlot(let, slot, value.ValueTemp);
        TrackCurryStageArgumentOwners(let, firstCurryStageArgumentOwner, value.ValueTemp);
        return transfersOwnedResult;
    }

    // After the let's value: the owners noted while lowering it are kept only when the bound value
    // is the very stage call that took the argument; the rest stay in the list for the function's
    // end. The stage's arena closure reads the owner, so it is kept past
    // the let when the let's result may hold that closure (Lowering.ArenaClosureOwnerKept).
    private void TrackCurryStageArgumentOwners(Expr.Let let, int firstOwner, int valueTemp)
    {
        if (_curryStageArgumentOwners.Count <= firstOwner)
        {
            return;
        }

        IrInst.CallClosure? stageCall = _tcoCtx is { } tco && PassesNameToSelfCall(let.Body, tco.SelfName, let.Name)
            ? null
            : DefiningStageCall(valueTemp);
        List<CurryStageArgumentOwner> passedOn = [];
        for (int index = firstOwner; index < _curryStageArgumentOwners.Count; index++)
        {
            CurryStageArgumentOwner owner = _curryStageArgumentOwners[index];
            if (!IsCurryStageArgumentOwnerOfThisFrame(owner))
            {
                continue;
            }

            bool boundStage = stageCall is not null && stageCall.ArgTemp == owner.ArgumentTemp;
            bool entryStage = !boundStage && ProgramEntryOwnsCurryStageArgument;
            if (!boundStage && !entryStage && FunctionCurryStageArgumentOwnerEnabled)
            {
                passedOn.Add(owner);
            }
            else if ((boundStage || entryStage)
                && GetOwnedTypeName(owner.Type) is { } typeName)
            {
                string name = $"$curry_stage_argument_{_curryStageArgumentOwnerCount++}";
                TrackOwnedValue(name, owner.Slot, typeName, isResource: false, definitionSpan: null, type: owner.Type, runtimeManaged: true);
                NoteUnlistedArenaClosureBorrow(LookupOwnedValue(name));
                LookupOwnedValue(name)!.ResultMayViewValue |= entryStage;
                LookupOwnedValue(name)!.MayBeAbsent = entryStage && EntryStageArgumentMayBeAbsentEnabled;
                if (!_curryStageArgumentOwnerNames.TryGetValue(let, out List<string>? names))
                {
                    names = [];
                    _curryStageArgumentOwnerNames[let] = names;
                }

                names.Add(name);
            }
        }

        _curryStageArgumentOwners.RemoveRange(firstOwner, _curryStageArgumentOwners.Count - firstOwner);
        // The rest are left for the function's own end (Lowering.FunctionCurryStageArgumentOwner).
        _curryStageArgumentOwners.AddRange(passedOn);
    }

    // In the program entry, a stage whose closure the let's value only passes on (`let h =
    // pick(n)(emitAdd("z")(rtOf(x)))`) still had its argument unowned: the let's scope owns it too,
    // its release placed at the scope's end, after every read of the let and of what it reached,
    // and kept, as the bound stage's is, when the scope's result may hold the closure
    // (GRC_NO_ENTRYCURRYSTAGEARGUMENTOWNER).
    // Such a stage may sit in one branch of the let's value (`let h = if c then pick(..)(stage)
    // else ..`): its slot is zero on the other paths, and the release skips it there
    // (GRC_NO_ENTRYSTAGEARGUMENTMAYBEABSENT).
    private static bool EntryStageArgumentMayBeAbsentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ENTRYSTAGEARGUMENTMAYBEABSENT") is null;

    private bool ProgramEntryOwnsCurryStageArgument
        => Environment.GetEnvironmentVariable("GRC_NO_ENTRYCURRYSTAGEARGUMENTOWNER") is null
            && _lambdaDepth == 0
            && _tcoCtx is null
            && _inliningInProgress.Count == 0
            && _activeFunctionOrigin is { Kind: IrFunctionOriginKind.ProgramEntry };

    // A stage result handed to the loop's next iteration outlives the let without being its
    // result: such an argument keeps no owner, as before.
    private static bool PassesNameToSelfCall(Expr body, string selfName, string name)
    {
        Stack<Expr> pending = new();
        pending.Push(body);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.Call)
            {
                List<Expr> arguments = [];
                if (CollectCallArgs(expression, arguments) is Expr.Var callee
                    && string.Equals(callee.Name, selfName, StringComparison.Ordinal)
                    && arguments.Exists(argument => MentionsOutsideCalleePosition(argument, name)))
                {
                    return true;
                }
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return false;
    }

    // A read of the name other than as the function a call applies (`f(1)` hands on only the
    // call's result).
    private static bool MentionsOutsideCalleePosition(Expr root, string name)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.Var variable && string.Equals(variable.Name, name, StringComparison.Ordinal))
            {
                return true;
            }

            List<Expr> arguments = [];
            if (expression is Expr.Call
                && CollectCallArgs(expression, arguments) is Expr.Var callee
                && string.Equals(callee.Name, name, StringComparison.Ordinal))
            {
                arguments.ForEach(pending.Push);
                continue;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return false;
    }

    private void KeepCurryStageArgumentOwnersOfEscapingClosure(Expr.Let let, (int Temp, TypeRef Type) result)
    {
        if (_curryStageArgumentOwnerNames.Remove(let, out List<string>? names))
        {
            foreach (string name in names)
            {
                KeepOwnerBorrowedByEscapingArenaClosure(name, result);
            }
        }
    }

    private IrInst.CallClosure? DefiningStageCall(int valueTemp)
    {
        for (int index = _inst.Count - 1; index >= Math.Max(0, _inst.Count - 256); index--)
        {
            if (_inst[index] is IrInst.CallClosure call && call.Target == valueTemp)
            {
                return call;
            }
        }

        return null;
    }
}
