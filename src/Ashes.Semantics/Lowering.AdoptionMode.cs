using Ashes.Frontend;

namespace Ashes.Semantics;

// The owned mode of an adopting function's body.
//
// The final stage of a chain with a mode record reads the record as its mode. In the owned mode the
// body owns the adopting parameter and every value a hand-over of it gave back (the summary's derived
// values, which no binder of the body rebinds), and hands each on owned:
//   - to the stage of a call that receives it, when that call returns the next closure: a self call
//     of the function at the adopting parameter's position stores the mode into the record of the
//     closure it gets back, at a slot known statically; any other call stores 1 into the returned
//     closure's last environment word when the closure it called carries bit 59;
//   - the final application of a call that took such a value over is not asked for an arena result,
//     so the result it hands back is reference-counted and owned.
// In the borrowed mode the mode word is 0: the stores write 0 or nothing, and the arena requests stay.
public sealed partial class Lowering
{
    // One owned mode a final stage reads: its record, the names of the values it covers, the
    // position of the adopting parameter in the chain, the label of the chain's first stage when the
    // chain starts at the function's own first parameter, and the chain's length.
    private sealed record AdoptionMode(
        AdoptionRecord Record,
        IReadOnlySet<string> Tracked,
        int HeadIndex,
        string? OuterLabel,
        int ChainCount);

    // A call application in an owned-mode body: the mode it reads, whether the applied argument is
    // a covered value, and the mode word.
    private readonly record struct AdoptionModeApplication(AdoptionMode Mode, bool HandsOver, bool SelfStage, int ModeTemp);

    private static bool AdoptionOwnedModeEnabled =>
        AdoptionRecordsEnabled && Environment.GetEnvironmentVariable("GRC_NO_ADOPTIONOWNEDMODE") is null;

    // While a final application of a call that took a covered value over is lowered: the mode word
    // that cancels its arena-result request; -1 otherwise.
    private int _adoptionArenaRequestModeTemp = -1;

    private IReadOnlySet<string> AdoptionTrackedNames(AdoptionStageFrame stage)
    {
        var tracked = new HashSet<string>(StringComparer.Ordinal) { stage.Lambda.ParamName };
        if (stage.Source is { } source
            && _ownershipSummariesByOrigin is { } summaries
            && summaries.TryGetValue(source, out FunctionOwnershipSummary? summary)
            && summary.GetAdoptableParameter(stage.Ordinal) is { } facts)
        {
            tracked.UnionWith(facts.DerivedValues);
        }

        return tracked;
    }

    // Whether an argument is a covered value: one of the names, or a call that took one over.
    private static bool IsAdoptionTrackedValue(Expr argument, IReadOnlySet<string> tracked)
    {
        switch (argument)
        {
            case Expr.Var variable:
                return tracked.Contains(variable.Name);
            case Expr.Call:
                var arguments = new List<Expr>();
                CollectCallArgs(argument, arguments);
                return arguments.Exists(inner => IsAdoptionTrackedValue(inner, tracked));
            default:
                return false;
        }
    }

    /// <summary>
    /// Before the application of argument <paramref name="index"/> of a call: in an owned-mode body,
    /// loads the mode word when the argument is a covered value, or when this is the final application
    /// of a call one of whose arguments is, and for the final application arms the arena-request gate;
    /// in any other caller, prepares the call's owned mode (Lowering.AdoptionCaller).
    /// </summary>
    private AdoptionModeApplication? BeginAdoptionModeApplication(
        AdoptionCallState state,
        Expr rootExpr,
        List<Expr> arguments,
        int index,
        TypeRef argumentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments,
        ref int argumentTemp)
    {
        if (!AdoptionOwnedModeEnabled)
        {
            return null;
        }

        if (_adoptionStageStack.Count > 0
            && _adoptionStageStack[^1] is { Modes.Count: > 0 } frame
            && BeginOwnedModeBodyApplication(frame, rootExpr, arguments, index) is { } application)
        {
            return application;
        }

        BeginAdoptionCallerApplication(state, rootExpr, arguments, index, argumentType, consumedRuntimeArguments, ref argumentTemp);
        BeginAdoptionCallerFinalApplication(state, arguments, index);
        return null;
    }

    private AdoptionModeApplication? BeginOwnedModeBodyApplication(
        AdoptionStageFrame frame,
        Expr rootExpr,
        List<Expr> arguments,
        int index)
    {
        bool final = index == arguments.Count - 1;
        foreach (AdoptionMode mode in frame.Modes)
        {
            bool handsOver = IsAdoptionTrackedValue(arguments[index], mode.Tracked);
            bool tookOver = final && arguments.Exists(argument => IsAdoptionTrackedValue(argument, mode.Tracked));
            if (!handsOver && !tookOver)
            {
                continue;
            }

            int modeTemp = NewTemp();
            Emit(new IrInst.LoadEnv(modeTemp, AdoptionRecordPlaceholder(frame.Label, mode.Record)));
            if (tookOver)
            {
                _adoptionArenaRequestModeTemp = modeTemp;
            }

            bool selfStage = handsOver
                && index == mode.HeadIndex
                && index + 1 == mode.ChainCount - 1
                && mode.OuterLabel is not null
                && TryResolveKnownFunctionLabel(rootExpr, out string label)
                && string.Equals(label, mode.OuterLabel, StringComparison.Ordinal);
            return new AdoptionModeApplication(mode, handsOver && !final, selfStage, modeTemp);
        }

        return null;
    }

    /// <summary>
    /// After the application: hands the covered value on owned when the call returned the next
    /// closure, settles an owned-mode caller's hand-over, and disarms the arena-request gate.
    /// </summary>
    private void EndAdoptionModeApplication(
        AdoptionCallState state,
        AdoptionModeApplication? application,
        List<Expr> arguments,
        int index,
        int stageClosureTemp,
        int returnedTemp,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        _adoptionArenaRequestModeTemp = -1;
        if (application is null)
        {
            EndAdoptionCallerApplication(state, arguments, index, stageClosureTemp, returnedTemp, consumedRuntimeArguments);
            return;
        }

        if (application is not { HandsOver: true } owned)
        {
            return;
        }

        if (owned.SelfStage)
        {
            // The returned closure is this function's own final stage, whose record for this mode
            // sits at a slot known once its captures are final.
            int envTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(envTemp, returnedTemp, 8));
            Emit(new IrInst.StoreMemOffset(
                envTemp,
                AdoptionRecordStorePlaceholder(_adoptionStageStack[^1].Label, owned.Mode.Record),
                owned.ModeTemp));
            return;
        }

        EmitAdoptionRecordHandOver(stageClosureTemp, returnedTemp, owned.ModeTemp);
    }

    // Stores 1 into the record of the closure a stage call returned, when the mode is owned and the
    // closure called carries bit 59: its call made the returned closure, whose last environment word
    // is the record. A caller's hand-over slot, when given, is set to 1 with it.
    private void EmitAdoptionRecordHandOver(int stageClosureTemp, int returnedTemp, int modeTemp, int handedSlot = -1)
    {
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, stageClosureTemp, 16));
        int shiftTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(shiftTemp, 59));
        int shiftedTemp = NewTemp();
        Emit(new IrInst.ShrInt(shiftedTemp, packedTemp, shiftTemp));
        int bitTemp = NewTemp();
        Emit(new IrInst.AndInt(bitTemp, shiftedTemp, modeTemp));
        string skipLabel = NewLabel("adoption_record_not_handed_over");
        Emit(new IrInst.JumpIfFalse(bitTemp, skipLabel));
        int envTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(envTemp, returnedTemp, 8));
        int returnedPackedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(returnedPackedTemp, returnedTemp, 16));
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, ClosureEnvironmentSizeMask));
        int sizeTemp = NewTemp();
        Emit(new IrInst.AndInt(sizeTemp, returnedPackedTemp, maskTemp));
        int addressTemp = NewTemp();
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(wordTemp, 8));
        int lastTemp = NewTemp();
        Emit(new IrInst.SubInt(lastTemp, sizeTemp, wordTemp));
        Emit(new IrInst.AddInt(addressTemp, envTemp, lastTemp));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreMemOffset(addressTemp, 0, oneTemp));
        if (handedSlot >= 0)
        {
            Emit(new IrInst.StoreLocal(handedSlot, oneTemp));
        }
        Emit(new IrInst.Label(skipLabel));
    }

    // The arena-result request word of a call, cleared in the owned mode while the gate is armed.
    private int GateArenaResultRequest(int requestTemp)
    {
        if (_adoptionArenaRequestModeTemp < 0)
        {
            return requestTemp;
        }

        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int keptTemp = NewTemp();
        Emit(new IrInst.XorInt(keptTemp, _adoptionArenaRequestModeTemp, oneTemp));
        int shiftedTemp = NewTemp();
        Emit(new IrInst.ShlInt(shiftedTemp, keptTemp, oneTemp));
        int gatedTemp = NewTemp();
        Emit(new IrInst.AndInt(gatedTemp, requestTemp, shiftedTemp));
        return gatedTemp;
    }
}
