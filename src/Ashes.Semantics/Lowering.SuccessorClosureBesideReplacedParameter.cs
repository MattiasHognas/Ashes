namespace Ashes.Semantics;

/// <summary>
/// A successor of a loop's arena-kept closure parameter that is an arena closure over a part of
/// another parameter the same back edge replaces (<c>moved(i + 1)(n)(mk(i))(wrap(st))</c>, where
/// <c>wrap</c> matches <c>f :: _</c> out of <c>st</c> and answers <c>given (u) -> f(Unit) + "!"</c>).
/// The replaced parameter is counted: the back edge gives its slot the normalized successor and
/// releases the old value, whose closures, texts or cells the arena closure still named without
/// a reference. The closure is copied onto the counted heap before that release, its environment
/// takes a reference of its own to each capture, and the parameter's owned slot takes the copy's
/// reference, which the next back edge or the exit releases. Copied only when the closure may reach
/// such a parameter, and when its header says that a copy owns its environment
/// (<c>GRC_NO_SUCCESSORCLOSUREBESIDEREPLACEDPARAMETER</c>).
/// </summary>
public sealed partial class Lowering
{
    // The reads of such copies in the back edge being emitted, with the slot that is non-zero when
    // the copy was made and the successor as it was before.
    private readonly Dictionary<int, (int MadeSlot, int OriginalTemp)> _successorClosuresOverReplacedParameters = [];

    private PendingTcoReset CopySuccessorClosuresOverReplacedParameters(PendingTcoReset info)
    {
        _successorClosuresOverReplacedParameters.Clear();
        if (!RuleSwitches.SUCCESSORCLOSUREBESIDEREPLACEDPARAMETER
            || LeavesClosureParameterBackEdgeOut
            || !_ownedClosureLoopParameters.TryGetValue(info.Tco, out List<OwnedClosureParameter>? placed))
        {
            return info;
        }

        List<int> replaced = [.. Enumerable.Range(0, info.ArgTypes.Length).Where(index =>
            info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc
            && Prune(info.ArgTypes[index]) is not TypeRef.TFun
            && !CanArenaReset(Prune(info.ArgTypes[index]))
            && !BackEdgeLeavesSlot(info, index))];
        if (replaced.Count == 0 && !SuccessorClosureOverRoundValueEnabled)
        {
            return info;
        }

        int[] successors = [.. info.ArgTemps];
        foreach (OwnedClosureParameter parameter in placed)
        {
            if (parameter.Ordinal >= successors.Length
                || BackEdgeHasCountedClosureSlot(info, parameter.Ordinal)
                || BackEdgeLeavesSlot(info, parameter.Ordinal)
                || Prune(info.ArgTypes[parameter.Ordinal]) is not TypeRef.TFun function
                || !IsOwnedClosureParameterType(function))
            {
                continue;
            }

            int successorTemp = successors[parameter.Ordinal];
            HashSet<int> reached = LocalSlotsReachingTemps([successorTemp]);
            if (replaced.Exists(index => reached.Contains(info.ParamSlots[index])
                    || CountedParameterFlowsAsCopiedClosure(info.Tco, info, index, parameter.Ordinal) && SuccessorNames(info, parameter.Ordinal, index))
                || SuccessorReachesRoundValue(info, successorTemp, reached))
            {
                successors[parameter.Ordinal] = EmitCopyOfSuccessorClosureOverReplacedParameter(successorTemp, parameter.ParamSlot);
            }
        }

        return info with { ArgTemps = successors };
    }

    private int EmitCopyOfSuccessorClosureOverReplacedParameter(int successorTemp, int paramSlot)
    {
        int valueSlot = NewLocal();
        int madeSlot = NewLocal();
        int zeroTemp = NewTemp();
        string doneLabel = NewLabel("successor_closure_over_replaced_parameter_done");
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(madeSlot, zeroTemp));
        Emit(new IrInst.StoreLocal(valueSlot, successorTemp));
        EmitSkipUnlessPresent(successorTemp, doneLabel);
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, successorTemp));
        int arenaTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(arenaTemp, countedTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(arenaTemp, doneLabel));
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, successorTemp, 16));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, ClosureEnvironmentOwnedWhenCopiedBit));
        int ownsTemp = NewTemp();
        Emit(new IrInst.AndInt(ownsTemp, packedTemp, bitTemp));
        EmitSkipUnlessPresent(ownsTemp, doneLabel);
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, successorTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(valueSlot, copyTemp));
        Emit(new IrInst.StoreLocal(paramSlot, copyTemp));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(madeSlot, oneTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, valueSlot));
        _successorClosuresOverReplacedParameters[resultTemp] = (madeSlot, successorTemp);
        return resultTemp;
    }

    // Before the owned slot asks the other holders for the reference of its successor: a copy made
    // on this round brings its own, and is held by nothing else.
    private void EmitTakeCopyOfSuccessorClosureOverReplacedParameter(int successorTemp, int takenSlot, string doneLabel)
    {
        if (!_successorClosuresOverReplacedParameters.TryGetValue(successorTemp, out (int MadeSlot, int OriginalTemp) copy))
        {
            return;
        }

        string notMadeLabel = NewLabel("successor_closure_over_replaced_parameter_not_made");
        int madeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(madeTemp, copy.MadeSlot));
        Emit(new IrInst.JumpIfFalse(madeTemp, notMadeLabel));
        Emit(new IrInst.StoreLocal(takenSlot, successorTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(notMadeLabel));
    }

    // A call answering a closure it read out of its argument (`moved(i + 1)(n)(mk(i))(headOf(st))`)
    // hands on the counted closure the replaced parameter holds, without a reference for its caller:
    // the owned slot took that closure for one the call returned with a reference, and both released
    // it. The slot retains it. A call whose result is known to be counted for its caller brings one
    // (GRC_NO_CLOSUREOFREPLACEDPARAMETERRETAINED).
    private bool SuccessorMayBeClosureOfReplacedParameter(int successorTemp)
        => RuleSwitches.CLOSUREOFREPLACEDPARAMETERRETAINED
            && _successorClosuresOverReplacedParameters.TryGetValue(successorTemp, out (int MadeSlot, int OriginalTemp) copy)
            && DefinitionOf(copy.OriginalTemp) is IrInst.CallKnown or IrInst.CallClosure
            && !IsRuntimeManagedResultTemp(copy.OriginalTemp)
            && !IsCallOfFunctionAnsweringItsOwnCountedResult(copy.OriginalTemp);

    // A call of a known function whose closure says that its result, when counted, is its caller's
    // (`part(x)` with `let part (x: Unit -> Str) = cl(x(Unit))`): the call made the closure and
    // brings its reference, where one read out of the argument brings none. The result's type may
    // be one the program keeps out of counted data, so its temp does not say so itself; retained
    // as well, the closure kept a reference nothing released, one closure a round
    // (GRC_NO_KNOWNCALLEEANSWERSOWNCLOSURE).
    private bool IsCallOfFunctionAnsweringItsOwnCountedResult(int resultTemp)
        => RuleSwitches.KNOWNCALLEEANSWERSOWNCLOSURE
            && CalleeOfClosureResult(resultTemp) is { } label
            && _bodyRuntimeManagedByLabel.GetValueOrDefault(label);

    // The callee noted for the call, in this body or in the list the body was lowered into before
    // its instructions were moved here: the call instruction itself is the same in both.
    private string? CalleeOfClosureResult(int resultTemp)
    {
        if (_closureResultCallees.TryGetValue((_inst, resultTemp), out string? label))
        {
            return label;
        }

        IrInst? call = DefinitionOf(resultTemp);
        foreach (((List<IrInst> body, int temp), string callee) in _closureResultCallees)
        {
            if (temp == resultTemp && call is not null && body.Exists(instruction => ReferenceEquals(instruction, call)))
            {
                return callee;
            }
        }

        return null;
    }

    private int SuccessorBeforeItsCopyOverReplacedParameter(int successorTemp)
        => _successorClosuresOverReplacedParameters.TryGetValue(successorTemp, out (int MadeSlot, int OriginalTemp) copy) ? copy.OriginalTemp : successorTemp;
}
