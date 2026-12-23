namespace Ashes.Semantics;

/// <summary>
/// A function whose result of a type with a function field is, on every path, the result of a call
/// that returns its cell owned (<c>if even then viaField(n) else viaCapture(n)</c>) returns that
/// cell owned too, and a caller that knows the function adopts it. A caller that reaches it through
/// a function forwarding its own caller's request (<c>if even then twoCalls(n) else r</c>) cannot
/// know: it asks, and nobody answered, since only a cell allocated by the returning function wrote
/// the hand-over. Such a join writes it as a fresh cell does, so the asking caller keeps the cell
/// in an owned slot (<c>GRC_NO_OWNEDCALLJOINHANDOVER</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool OwnedCallJoinHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDCALLJOINHANDOVER") is null;

    private bool IsOwnedJoinOfCallResults(int resultTemp)
        => OwnedCallJoinHandOverEnabled
            && JoinedClosureHolderRequestEnabled
            && IsRuntimeManagedResultTemp(resultTemp)
            && DefinitionOf(resultTemp) is IrInst.LoadLocal
            && EveryJoinedStoreIsAnOwnedCallResult(resultTemp, 0);

    private static bool OwnedCallArmKeptEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDCALLARMKEPT") is null;

    // A returned join of an arm that owns its cell (a call returning it owned, the retain of a let
    // the arm returns) and an arm that does not (a parameter, a call that may only borrow) is no
    // owned result, so no caller adopts the cell: `if even then viaCapture(n) else r`. The owned
    // arm's reference is kept in an owned slot. The return then gives the result a reference of its
    // own and releases the slots behind it, or hands the slot's value over to a caller that asks
    // (`GRC_NO_OWNEDCALLARMKEPT`). An arm read anywhere but in the join may have another owner and
    // is left alone. Returns the result type it was given.
    private TypeRef KeepOwnedCallArmsBesideKeptResults(int bodyTemp, TypeRef resultType, bool inLoop)
    {
        if (!OwnedCallArmKeptEnabled
            || !GeneralRcEnabled
            || !JoinedClosureHolderRequestEnabled
            || inLoop
            || _tcoCtx is not null
            || _generalRcBackEdgeLoop is not null
            || !RequestsClosureHolderResult(resultType)
            || IsRuntimeManagedResultTemp(bodyTemp))
        {
            return resultType;
        }

        List<(int Temp, IrInst Definition)> arms = [];
        CollectOwnedArmsReturnedThroughJoins(bodyTemp, arms, 0);
        foreach ((int temp, IrInst definition) in arms)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, definition));
            if (index < 0
                || (definition is IrInst.CallClosure call
                    && (_tupleResultPartsRequests.ContainsKey(call) || _withdrawnTupleResultPartsRequests.ContainsKey(call))))
            {
                continue;
            }

            int ownedSlot = NewLocal();
            _inst.Insert(index + 1, new IrInst.StoreLocal(ownedSlot, temp));
            ShiftRecordedInstructionIndices(index, 1);
            HandedOverClosureResults().Temps.Add(temp);
            RegisterGeneralRcOwnedSlot(ownedSlot, Prune(resultType));
        }

        return resultType;
    }

    // The references an arm of the returned join owns and nothing else reads: an owned call
    // result, or the retain of a value the arm returns as it is (`then v`).
    private void CollectOwnedArmsReturnedThroughJoins(int temp, List<(int Temp, IrInst Definition)> arms, int depth)
    {
        if (depth >= 16)
        {
            return;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.CallClosure call when depth > 0 && IsRuntimeManagedResultTemp(temp):
                arms.Add((temp, call));
                break;
            case IrInst.RcDup { RuntimeManaged: true } retain when depth > 0 && IsRuntimeManagedResultTemp(temp):
                arms.Add((temp, retain));
                break;
            case IrInst.LoadLocal normalized when depth > 0 && IsNormalizedOwnedCallResult(temp):
                arms.Add((temp, normalized));
                break;
            case IrInst.Borrow borrow when UseCountOfTemp(borrow.SourceTemp) == 1:
                CollectOwnedArmsReturnedThroughJoins(borrow.SourceTemp, arms, depth + 1);
                break;
            case IrInst.LoadLocal load when _inst.Count(instruction => instruction is IrInst.LoadLocal other && other.Slot == load.Slot) == 1:
                foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList())
                {
                    if (UseCountOfTemp(store.Source) == 1)
                    {
                        CollectOwnedArmsReturnedThroughJoins(store.Source, arms, depth + 1);
                    }
                }

                break;
        }
    }

    private static bool NormalizedCallArmKeptEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDCALLARMKEPT") is null;

    // The results LowerCallConditionalNormalizeResult made owned on every path, by function body:
    // the call's own cell or its copy, read back from the slot either was stored into. An arm
    // returning one (`if .. then pick(k)(r)(n) else r`, whose callee the lowering cannot name) owns
    // it as it owns a known callee's result (GRC_NO_NORMALIZEDCALLARMKEPT).
    private readonly Dictionary<object, HashSet<int>> _normalizedOwnedCallResults = NewFunctionTempNotes();

    private void NoteNormalizedOwnedCallResult(int resultTemp)
        => NoteFunctionTemp(_normalizedOwnedCallResults, resultTemp);

    private bool IsNormalizedOwnedCallResult(int temp)
        => NormalizedCallArmKeptEnabled
            && IsRuntimeManagedResultTemp(temp)
            && IsNotedFunctionTemp(_normalizedOwnedCallResults, temp);

    private static bool NormalizedReturnHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDRETURNHANDOVER") is null;

    // A function returning such a result itself (`given (m) -> pick(k)(m + i)`) owns it on every
    // path and announces it in its closure's header only. A caller that reaches the function through
    // a forwarder (`app f = f(0)`) reads the mask, not that header, so the return answers there
    // too; a caller that adopts by the header keeps no second reference
    // (GRC_NO_NORMALIZEDRETURNHANDOVER).
    private bool IsReturnedNormalizedCallResult(int temp)
        => NormalizedReturnHandOverEnabled && IsNormalizedOwnedCallResult(temp);

    private static bool OwnedLetArmHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDLETARMHANDOVER") is null;

    // Whether every value the join may hold is one the returning function owns: a call's owned
    // result, or, beside such a call, the retain of a let the arm returns or a counted cell the
    // arm built (`let v = viaCapture(n) in if .. then v else viaField(n)`), which own their cell
    // as the call's result does (GRC_NO_OWNEDLETARMHANDOVER).
    // A loop parameter's slot is no join: what is stored into it are the successors of the back
    // edges, and its first value, the caller's argument, is stored by nothing a walk can see. A
    // loop building a counted cell for the next iteration (`ea(i + 1)(n)(Cell(..))`) made the
    // parameter itself read as a join of cells the function owns. The exit returning the parameter
    // beside one returning a new cell then kept the parameter in an owned slot, and the loop's exit
    // released it once more. Every walk that reads what a value is from the stores into its slot
    // (a cell or closure made here, a call's owned result, a tuple or cell built here) stops at
    // such a slot (`GRC_NO_LOOPPARAMETERISNOJOIN`).
    private bool IsLoopParameterRead(int slot)
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPPARAMETERISNOJOIN") is null
            && _tcoCtx is { } tco
            && tco.ParamSlots.Contains(slot);

    private bool EveryJoinedStoreIsAnOwnedCallResult(int temp, int depth)
    {
        if (depth >= 16)
        {
            return false;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.CallClosure:
                return depth > 0 && IsRuntimeManagedResultTemp(temp);
            case IrInst.LoadLocal when depth > 0 && IsNormalizedOwnedCallResult(temp):
                return true;
            case IrInst.RcDup { RuntimeManaged: true } or IrInst.AllocAdt { RuntimeManaged: true }:
                return OwnedLetArmHandOverEnabled && depth > 0 && IsRuntimeManagedResultTemp(temp);
            case IrInst.LoadLocal load when IsLoopParameterRead(load.Slot):
                return false;
            case IrInst.LoadLocal load:
                List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot)];
                return stores.Count > 0
                    && stores.Any(store => !IsNoMatchPlaceholder(store.Source))
                    && stores.All(store => IsNoMatchPlaceholder(store.Source)
                        || EveryJoinedStoreIsAnOwnedCallResult(store.Source, depth + 1));
            default:
                return false;
        }
    }
}
