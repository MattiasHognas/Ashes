using Ashes.Frontend;

namespace Ashes.Semantics;

// The caller side of the adopting-parameter protocol: a call of an adopting generic function, made by
// a caller that knows the argument's concrete type, in the owned mode.
//
// The caller picks the owned mode for a saturated call when the argument at the adopting position is
// of a general-contract type, so it is handed over as a reference of its own (the generic-argument
// hand-over: a retained reference, or a reference-counted copy of an arena value), and every closure
// the function hands the value to is an argument whose stage carries bit 59. After the adopting stage
// returns its next closure, and when the closure it called carries bit 59, the caller stores 1 into
// that closure's record and marks the handed reference adopted, so its release after the call is
// skipped. The final application is not asked for an arena result, and the call's result is taken
// over as owned.
public sealed partial class Lowering
{
    private static bool AdoptionCallerEnabled =>
        AdoptionOwnedModeEnabled && Environment.GetEnvironmentVariable("GRC_NO_ADOPTIONCALLER") is null;

    // One call's owned-mode state across its applications.
    private sealed class AdoptionCallState
    {
        // The application index of the adopting argument; -1 when the call is not in the owned mode.
        public int AdoptingIndex { get; set; } = -1;

        // The local holding 1 once the hand-over happened at run time.
        public int ModeSlot { get; set; } = -1;
    }

    // The final call results whose callee took a value over in the owned mode, by function and result
    // temp: the local holding the mode, read when the result's ownership is settled.
    private readonly Dictionary<(object Function, int Temp), int> _adoptionOwnedResultModeSlots = [];

    /// <summary>
    /// Before the application of the adopting argument: whether the call is in the owned mode. The
    /// argument has been lowered, so its type is known.
    /// </summary>
    private void BeginAdoptionCallerApplication(
        AdoptionCallState state,
        Expr rootExpr,
        List<Expr> arguments,
        int index,
        TypeRef argumentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments,
        ref int argumentTemp)
    {
        if (!AdoptionCallerEnabled
            || index == arguments.Count - 1
            || state.AdoptingIndex >= 0
            || !IsGeneralRcValueType(Prune(argumentType))
            || GetOwnershipSummaryForCallRoot(rootExpr) is not { } summary)
        {
            return;
        }

        foreach (ParameterAdoptionFacts facts in GetGenericAdoptingParameters(summary))
        {
            if (SummaryParameterIndex(arguments, index) == facts.Ordinal
                && arguments.Count - SummaryParameterIndex(arguments, 0) >= summary.Parameters.Count
                && facts.CapturedClosureRoutes.Count == 0
                && facts.ClosureParameterRoutes.All(route => RouteTakesOver(arguments, route)))
            {
                state.AdoptingIndex = index;
                state.ModeSlot = NewLocal();
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                Emit(new IrInst.StoreLocal(state.ModeSlot, zeroTemp));

                // The value goes as a reference of its own (retained, or copied onto the
                // reference-counted heap), which the caller releases after the call unless the
                // callee adopted it.
                argumentTemp = EmitHandedOverGenericStringArgument(argumentTemp, Prune(argumentType), consumedRuntimeArguments);
                return;
            }
        }
    }

    // Whether the argument at a route is a known function, or a partial application of one, whose next
    // stage carries bit 59.
    private bool RouteTakesOver(List<Expr> arguments, int route)
    {
        int applicationIndex = -1;
        for (int i = 0; i < arguments.Count; i++)
        {
            if (SummaryParameterIndex(arguments, i) == route)
            {
                applicationIndex = i;
                break;
            }
        }

        if (applicationIndex < 0)
        {
            return false;
        }

        var applied = new List<Expr>();
        Expr root = CollectCallArgs(arguments[applicationIndex], applied);
        List<string> labels = [];
        if (TryResolveKnownFunctionLabel(root, out string known))
        {
            labels.Add(known);
        }
        else if (!TryResolveLocalClosureLabels(root, labels))
        {
            return false;
        }

        return labels.All(label => AppliedStageTakesOver(label, applied.Count));
    }

    private bool AppliedStageTakesOver(string label, int appliedCount)
    {
        for (int i = 0; i < appliedCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? next))
            {
                return false;
            }

            label = next;
        }

        return StageTakesOverHandedArgument(label);
    }

    private static bool LocalClosureRouteEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOCALCLOSUREROUTE") is null;

    // A local bound to another local closure (`let step = keep`) or to a conditional choice between
    // them (`let step = if flip then keep else drop`) is followed through its stores to every closure
    // it can hold; off, only a local whose one store is a closure construction resolves.
    private static bool LocalClosureAliasRouteEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOCALCLOSUREALIASROUTE") is null;

    // A choice between top-level functions reads them from the environment of the function that chooses,
    // where no closure construction stands to end at: the index of a known function names its label.
    private static bool CapturedFunctionRouteEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDFUNCTIONROUTE") is null;

    // The code labels of the closures a `let` in the function being lowered can hold: every store of
    // its slot, followed through locals and borrows, must end at a closure construction or at a known
    // function of the environment, so every read of it is one of those closures.
    private bool TryResolveLocalClosureLabels(Expr root, List<string> labels)
    {
        int? slot = !LocalClosureRouteEnabled || root is not Expr.Var variable
            ? null
            : Lookup(variable.Name) switch
            {
                Binding.Local local => local.Slot,
                Binding.Scheme scheme => scheme.Slot,
                _ => null,
            };
        return slot is not null
            && CollectSlotClosureLabels(slot.Value, labels, LocalClosureAliasRouteEnabled ? 8 : 0, allowManyStores: false);
    }

    private bool CollectSlotClosureLabels(int slot, List<string> labels, int depth, bool allowManyStores)
    {
        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        if (stores.Count == 0 || (stores.Count != 1 && !allowManyStores))
        {
            return false;
        }

        foreach (IrInst.StoreLocal store in stores)
        {
            if (allowManyStores && stores.Count > 1 && StoresNoValueOfUnmatched(store))
            {
                continue;
            }

            if (!CollectTempClosureLabels(store.Source, labels, depth))
            {
                return false;
            }
        }

        return labels.Count > 0;
    }

    private static bool MatchedClosureRouteEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_MATCHEDCLOSUREROUTE") is null;

    // Behind its last arm a match stores 0 into the slot its arms join in. The checker lets no value
    // through to there, so the store stands for no closure.
    private bool StoresNoValueOfUnmatched(IrInst.StoreLocal store)
        => MatchedClosureRouteEnabled
            && _inst.Exists(instruction => instruction is IrInst.LoadConstInt { Value: 0 } none && none.Target == store.Source);

    private bool CollectTempClosureLabels(int temp, List<string> labels, int depth)
    {
        switch (_inst.LastOrDefault(instruction => DefinesTemp(instruction, temp)))
        {
            case IrInst.MakeClosure closure:
                labels.Add(closure.FuncLabel);
                return true;
            case IrInst.MakeClosureStack closure:
                labels.Add(closure.FuncLabel);
                return true;
            case IrInst.Borrow borrow when depth > 0:
                return CollectTempClosureLabels(borrow.SourceTemp, labels, depth - 1);
            case IrInst.LoadLocal load when depth > 0:
                return CollectSlotClosureLabels(load.Slot, labels, depth - 1, allowManyStores: true);
            case IrInst.LoadEnv load when CapturedFunctionRouteEnabled
                && _knownFunctionLabelsByEnvIndex.TryGetValue(load.Index, out string? captured):
                labels.Add(captured);
                return true;
            case IrInst.CallClosure call when BoundPartialApplicationRouteEnabled && depth > 0:
                List<string> applied = [];
                return CollectTempClosureLabels(call.ClosureTemp, applied, depth - 1) && AddReturnedClosureLabels(applied, labels);
            case IrInst.CallKnown call when BoundPartialApplicationRouteEnabled:
                return AddReturnedClosureLabels([call.FuncLabel], labels);
            default:
                return false;
        }
    }

    // A partial application a `let` binds (`let step = mark(prefix)`) is the closure the applied
    // function returns.
    private static bool BoundPartialApplicationRouteEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_BOUNDPARTIALAPPLICATIONROUTE") is null;

    private bool AddReturnedClosureLabels(List<string> applied, List<string> labels)
    {
        foreach (string label in applied)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? returned))
            {
                return false;
            }

            labels.Add(returned);
        }

        return true;
    }

    // The mode word gating the final application's arena request, or -1.
    private int BeginAdoptionCallerFinalApplication(AdoptionCallState state, List<Expr> arguments, int index)
    {
        if (state.AdoptingIndex < 0 || index != arguments.Count - 1)
        {
            return -1;
        }

        int modeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(modeTemp, state.ModeSlot));
        _adoptionArenaRequestModeTemp = modeTemp;
        return modeTemp;
    }

    /// <summary>
    /// After an application of an owned-mode call: at the adopting argument, hands it over when the
    /// closure called carries bit 59; at the final application, notes the result for its takeover.
    /// </summary>
    private void EndAdoptionCallerApplication(
        AdoptionCallState state,
        List<Expr> arguments,
        int index,
        int stageClosureTemp,
        int returnedTemp,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (state.AdoptingIndex < 0)
        {
            return;
        }

        if (index == arguments.Count - 1)
        {
            _adoptionOwnedResultModeSlots[(TempNoteScopeKey, returnedTemp)] = state.ModeSlot;
            return;
        }

        if (index != state.AdoptingIndex)
        {
            return;
        }

        int handedIndex = HandedOverGenericArgumentIndex(returnedTemp, consumedRuntimeArguments, out int argumentTemp);
        if (argumentTemp < 0)
        {
            state.AdoptingIndex = -1;
            return;
        }

        if (handedIndex >= 0)
        {
            // The generic-argument hand-over passed a reference of its own; adopting it skips the
            // caller's release of that reference after the call.
            int oneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(oneTemp, 1));
            EmitAdoptionRecordHandOver(stageClosureTemp, returnedTemp, oneTemp, state.ModeSlot);
            int adoptedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(adoptedTemp, state.ModeSlot));
            consumedRuntimeArguments[handedIndex] = consumedRuntimeArguments[handedIndex] with { AdoptionFlagTemp = adoptedTemp };
            return;
        }

        // The argument was not handed over as a reference of its own: the call stays borrowed.
        state.AdoptingIndex = -1;
    }

    // The consumed argument the generic-argument hand-over registered for the stage call that
    // produced returnedTemp: the reference passed, with a never-adopted flag.
    private int HandedOverGenericArgumentIndex(int returnedTemp, List<ConsumedRuntimeArgument> consumedRuntimeArguments, out int argumentTemp)
    {
        argumentTemp = -1;
        for (int i = _inst.Count - 1; i >= 0 && i >= _inst.Count - 64; i--)
        {
            if (_inst[i] is IrInst.CallClosure call && call.Target == returnedTemp)
            {
                argumentTemp = call.ArgTemp;
                break;
            }
        }

        if (argumentTemp < 0)
        {
            return -1;
        }

        for (int i = consumedRuntimeArguments.Count - 1; i >= 0; i--)
        {
            if (consumedRuntimeArguments[i] is { AdoptionFlagTemp: >= 0 } argument
                && argument.Temp == argumentTemp
                && _inst.LastOrDefault(instruction => instruction is IrInst.LoadConstInt constant && constant.Target == argument.AdoptionFlagTemp) is IrInst.LoadConstInt { Value: 0 })
            {
                return i;
            }
        }

        return -1;
    }

    // The result-ownership flag of a call whose callee took a value over in the owned mode: owned
    // when the hand-over happened.
    private int OrAdoptionOwnedResultFlag(int resultTemp, int flagTemp)
    {
        if (!_adoptionOwnedResultModeSlots.Remove((TempNoteScopeKey, resultTemp), out int modeSlot))
        {
            return flagTemp;
        }

        int modeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(modeTemp, modeSlot));
        if (flagTemp < 0)
        {
            return modeTemp;
        }

        int ownedTemp = NewTemp();
        Emit(new IrInst.OrInt(ownedTemp, flagTemp, modeTemp));
        return ownedTemp;
    }
}
