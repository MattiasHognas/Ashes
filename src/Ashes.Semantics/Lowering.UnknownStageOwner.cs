using Ashes.Frontend;

namespace Ashes.Semantics;

// The owner of a stage a generic function applied without knowing it (`let use g = g(xs)(0)`). The
// result may point into the stage, so the function can neither release it nor, when the stage
// captures a list or a map, take it as an arena copy (Lowering.UnknownCallerStageArenaCopy.cs). A
// caller that names the function and knows the result's type can: once its result is settled,
// nothing reads the stage. Such a caller sets a bit of the ownership word of its own and passes the
// address of a cell whose second word is an empty list; the function takes each stage whole and
// pushes it onto that list, and the caller releases the list: at once behind a result that holds
// nothing of it, and otherwise when it returns, unless its own result reaches the call's. The first
// word stays the hand-over mask of the result, so a call asking for the parts of its result uses
// the same cell; a function that hands its caller's word on to an unknown closure (`through f g =
// f(g)`) hands the cell on with it. Without the bit a stage is asked for as an arena value, as before
// (GRC_NO_UNKNOWNSTAGEOWNER).
public sealed partial class Lowering
{
    private static bool UnknownStageOwnerEnabled
        => UnknownCallerStageCopyEnabled
            && KeptOwnerHandOverEnabled
            && WholeResultHandOverEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNSTAGEOWNER") is null;

    // Above every address and below the sign: the address bits leave it out.
    private const long UnknownStageOwnersRequestBit = 1L << 56;

    private static readonly TypeRef UnknownStageOwnersType =
        new TypeRef.TList(new TypeRef.TFun(new TypeRef.TInt(), new TypeRef.TInt()));

    // The functions applying such stages, or handing their caller's word to an unknown closure.
    private readonly HashSet<string> _unknownStageFunctionLabels = new(StringComparer.Ordinal);

    // The functions such a function is lowered inside of: its own earlier stages, which are not
    // always known by the label of the closure they return (a dictionary-taking one's are not), and
    // any function around it, whose caller then passes a cell nothing is written to.
    private readonly HashSet<string> _unknownStageOuterLabels = new(StringComparer.Ordinal);

    private void NoteUnknownStageFunction(string label)
    {
        _unknownStageFunctionLabels.Add(label);
        _unknownStageOuterLabels.UnionWith(_loweringFunctionLabels);
    }

    // Set while the application of a stage before the last to an unknown closure is lowered.
    private bool _unknownStageApplied;

    // The call being lowered asks for the stages; the request once its cell is made.
    private TypeRef? _asksUnknownStageOwners;

    private (int CellTemp, int CallTemp, TypeRef ResultType)? _unknownStageOwnersRequest;

    private void NoteUnknownStageOwnersOfCall(Expr rootExpr, int argumentCount, bool isLast, TypeRef resultType)
    {
        _asksUnknownStageOwners = null;
        if (!isLast || !UnknownStageOwnerEnabled || !GeneralRcEnabled || _inCoroutineBody)
        {
            return;
        }

        if (Prune(resultType) is TypeRef.TVar
            && CallRoot(rootExpr) is Expr.Var
            && !TryResolveKnownFunctionLabel(rootExpr, out _)
            && _loweringFunctionLabels.TryPeek(out string? current))
        {
            NoteUnknownStageFunction(current);
            return;
        }

        if (_unknownStageFunctionLabels.Count > 0
            && _appliedKeptOwnerContract is null
            && TakesUnknownStageOwners(resultType)
            && CalleeMayApplyUnknownStages(rootExpr, argumentCount))
        {
            _asksUnknownStageOwners = resultType;
        }
    }

    // A constrained generic function (`use g h = g(xs)(1) + h(xs)(2)`) is applied to its
    // dictionaries first: the chain's last application asks as a call's does.
    private void NoteUnknownStageOwnersOfChain(Expr rootExpression, int applicationCount, bool isLast, TypeRef resultType)
    {
        _asksUnknownStageOwners = isLast
            && UnknownStageOwnerEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && _unknownStageFunctionLabels.Count > 0
            && TakesUnknownStageOwners(resultType)
            && CalleeMayApplyUnknownStages(rootExpression, applicationCount)
                ? resultType
                : null;
    }

    // A tuple a function hands on from a closure it cannot name comes back as that closure's own
    // call would return it: counted unless an arena result is asked for.
    private bool RequestsArenaTupleThroughUnknownStages(Expr rootExpr, int argumentCount, TypeRef resultType)
        => UnknownStageOwnerEnabled
            && Prune(resultType) is TypeRef.TTuple
            && CalleeMayApplyUnknownStages(rootExpr, argumentCount)
            && !ContainsUnresolvedLayoutType(resultType, [])
            && !IsGeneralRcValueType(resultType)
            && CanNormalizeRuntimeManagedResultIntoArena(resultType);

    // A loop keeps what it cannot release at once until it returns, and its result is not followed
    // through its own parameters: it asks only for results it owns by themselves.
    private bool TakesUnknownStageOwners(TypeRef resultType)
    {
        TypeRef result = Prune(resultType);
        return result is not TypeRef.TFun
            && !ContainsUnresolvedLayoutType(result, [])
            && !HasFreeTypeVariables(result)
            && ((_tcoCtx ?? _generalRcBackEdgeLoop) is null
                || CanArenaReset(result)
                || result is TypeRef.TStr
                || IsGeneralRcValueType(result));
    }

    private bool CalleeMayApplyUnknownStages(Expr rootExpr, int argumentCount)
    {
        if (!TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return false;
        }

        for (int i = 1; i < argumentCount; i++)
        {
            if (!TryGetStageReturnedClosureLabel(label, out string nextLabel))
            {
                return _unknownStageOuterLabels.Contains(label);
            }

            label = nextLabel;
        }

        return _unknownStageFunctionLabels.Contains(label);
    }

    // A function handing its caller's word to a closure it cannot name returns that closure's
    // result as it is, so its caller asks as it would ask that closure: for the parts of a tuple,
    // and for an arena list when the function's own header does not say its result is owned.
    private int[]? PartsThroughUnknownStageFunction(string label, int[] candidates)
        => UnknownStageOwnerEnabled && _unknownStageFunctionLabels.Contains(label)
            ? UnknownCalleeTupleResultParts(candidates, listHeads: false)
            : null;

    private bool RequestsArenaListUnlessOwned(Expr rootExpr, int argumentCount, TypeRef resultType)
        => UnknownStageOwnerEnabled
            && Prune(resultType) is TypeRef.TList
            && GetCallCopyOutKind(resultType, out _, out _) == CopyOutKind.List
            && CalleeMayApplyUnknownStages(rootExpr, argumentCount)
            && !IsDirectRuntimeManagedFunctionCall(rootExpr, argumentCount, resultType);

    // The ownership word asking for the stages: with the cell a parts request already made, whose
    // second word is emptied, or with one of its own.
    private int EmitUnknownStageOwnersRequest(int ownershipWordTemp, int callTemp, int sharedCellTemp)
    {
        if (_asksUnknownStageOwners is not { } resultType)
        {
            return ownershipWordTemp;
        }

        _asksUnknownStageOwners = null;
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int cellTemp = sharedCellTemp;
        if (cellTemp < 0)
        {
            cellTemp = NewTemp();
            Emit(new IrInst.Alloc(cellTemp, 16));
            Emit(new IrInst.StoreMemOffset(cellTemp, 0, zeroTemp));
        }

        Emit(new IrInst.StoreMemOffset(cellTemp, 8, zeroTemp));
        _unknownStageOwnersRequest = (cellTemp, callTemp, resultType);
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, UnknownStageOwnersRequestBit));
        int requestTemp = NewTemp();
        Emit(new IrInst.OrInt(requestTemp, bitTemp, cellTemp));
        if (ownershipWordTemp < 0)
        {
            return requestTemp;
        }

        // On the left, so a withdrawal of an arena-result request still follows the right operand.
        int wordTemp = NewTemp();
        Emit(new IrInst.OrInt(wordTemp, requestTemp, ownershipWordTemp));
        return wordTemp;
    }

    // The application of an unknown closure to an argument before the last: asked for whole when
    // this function's caller takes the stage, and as an arena value otherwise.
    private bool TryEmitUnknownStageCall(int target, int closureTemp, int argumentTemp, bool borrowsArgument, int ownershipWordTemp)
    {
        bool applied = _unknownStageApplied;
        _unknownStageApplied = false;
        if (!applied
            || !UnknownStageOwnerEnabled
            || _collectInferredTraitElaboration
            || !_loweringFunctionLabels.TryPeek(out string? label))
        {
            return false;
        }

        NoteUnknownStageFunction(label);
        int callerWordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(callerWordTemp));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, UnknownStageOwnersRequestBit));
        int requestedTemp = NewTemp();
        Emit(new IrInst.AndInt(requestedTemp, callerWordTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int askedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(askedTemp, requestedTemp, zeroTemp));
        int maskCellTemp = NewTemp();
        Emit(new IrInst.Alloc(maskCellTemp, 8));
        Emit(new IrInst.StoreMemOffset(maskCellTemp, 0, zeroTemp));
        int requestTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestTemp, TupleResultPartsRequestBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.OrInt(wholeTemp, requestTemp, maskCellTemp));
        int wholeWhenAskedTemp = NewTemp();
        Emit(new IrInst.MulInt(wholeWhenAskedTemp, wholeTemp, askedTemp));
        int arenaTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(arenaTemp, ArenaResultRequestBit));
        int wordTemp = NewTemp();
        Emit(new IrInst.OrInt(wordTemp, wholeWhenAskedTemp, arenaTemp));
        if (ownershipWordTemp >= 0)
        {
            int combinedTemp = NewTemp();
            Emit(new IrInst.OrInt(combinedTemp, wordTemp, ownershipWordTemp));
            wordTemp = combinedTemp;
        }

        EmitClosureCall(target, closureTemp, argumentTemp, borrowsArgument, wordTemp);
        EmitUnknownStagePush(target, maskCellTemp);
        return true;
    }

    private bool NoteUnknownStageApplied() => _unknownStageApplied = true;

    // The answer of a function whose result is a counted closure it owns to a caller asking for it
    // both ways: whole, whatever the closure captures. A result already handed over whole is
    // answered for again, which changes nothing.
    private void HandStageToUnknownCallerWhole(int resultTemp)
    {
        if (!UnknownStageOwnerEnabled)
        {
            return;
        }

        string skipLabel = NewLabel("unknown_stage_whole_not_requested");
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        EmitJumpUnlessMaskBit(wordTemp, TupleResultPartsRequestBit, skipLabel);
        EmitJumpUnlessMaskBit(wordTemp, ArenaResultRequestBit, skipLabel);
        EmitSkipUnlessReferenceCounted(resultTemp, skipLabel);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(skipLabel));
    }

    // A stage handed over, pushed onto the list in the caller's cell: the caller owns it. It is
    // handed over only when it was asked for whole, so the caller's word holds the cell.
    private void EmitUnknownStagePush(int stageTemp, int maskCellTemp)
    {
        string doneLabel = NewLabel("unknown_stage_owner_none");
        EmitJumpUnlessMaskBit(EmitHandOverMaskLoad(maskCellTemp), WholeResultHandedOverBit, doneLabel);
        EmitSkipUnlessReferenceCounted(stageTemp, doneLabel);
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        int addressBitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(addressBitsTemp, TupleResultPartsMaskAddressBits));
        int cellTemp = NewTemp();
        Emit(new IrInst.AndInt(cellTemp, wordTemp, addressBitsTemp));
        int previousTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(previousTemp, cellTemp, 8));
        int ownersTemp = NewTemp();
        Emit(new IrInst.Alloc(ownersTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(ownersTemp, 0, stageTemp));
        Emit(new IrInst.StoreMemOffset(ownersTemp, 8, previousTemp));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, ownersTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    // Once the call is finished: a scalar, or a result this function owns a counted copy of, holds
    // nothing of the stages, and their list is released at once; behind any other result it is kept
    // as the owners a callee hands over are.
    private void ReceiveUnknownStageOwners(int resultTemp)
    {
        if (_unknownStageOwnersRequest is not var (cellTemp, callTemp, resultType))
        {
            return;
        }

        _unknownStageOwnersRequest = null;
        MoveRestoredHandOverMaskCellToStack(cellTemp);
        if (!CanArenaReset(Prune(resultType)) && !IsRuntimeManagedResultTemp(resultTemp))
        {
            EmitKeptOwnerReceipt(new KeptOwnerRequest(cellTemp, callTemp, new KeptOwnerContract(0, UnknownStageOwnersType), resultType, []));
            return;
        }

        string doneLabel = NewLabel("unknown_stage_owners_none");
        int ownersTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(ownersTemp, cellTemp, 8));
        EmitSkipUnlessReferenceCounted(ownersTemp, doneLabel);
        EmitRuntimeManagedChildDrop(ownersTemp, UnknownStageOwnersType);
        Emit(new IrInst.Label(doneLabel));
    }
}
