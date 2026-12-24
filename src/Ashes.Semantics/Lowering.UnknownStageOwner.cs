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

    // The call being lowered applies a closure this function cannot name to several arguments, and
    // passes its caller's list of owners on.
    private bool _passesUnknownStageOwnersOn;

    // The call being lowered asks for the stages; the request once its cell is made.
    private TypeRef? _asksUnknownStageOwners;

    private (int CellTemp, int CallTemp, TypeRef ResultType)? _unknownStageOwnersRequest;

    // The functions that may push owners of their own beside the stages, their callers' lists or a
    // function's around them included.
    private readonly HashSet<string> _keptOwnerPushingLabels = new(StringComparer.Ordinal);

    // Nothing is ever pushed when the callee pushes no owner of its own and every closure it is
    // given is a local function whose stages all stay in the arena (`foldLeft(prepend)([])(map)`).
    // Asked all the same, the caller kept an owned slot for the list, so its own result was settled as
    // one that may point into it: a counted result took a second reference, never released
    // (GRC_NO_SILENTSTAGESUNASKED).
    private bool HandsNoStageOver(Expr rootExpr, List<Expr> arguments)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SILENTSTAGESUNASKED") is not null
            || !TryResolveStageApplyingLabel(rootExpr, out string callee)
            || _keptOwnerPushingLabels.Contains(callee)
            || SchemeResultType(rootExpr, 0) is not { Type: var calleeType })
        {
            return false;
        }

        foreach (Expr argument in arguments)
        {
            if (Prune(calleeType) is not TypeRef.TFun parameter)
            {
                return false;
            }

            calleeType = parameter.Ret;
            if (Prune(parameter.Arg) is TypeRef.TFun
                ? !IsLocalFunctionOfArenaStages(argument)
                : OwnersThroughListResultEnabled && HoldsClosurePart(parameter.Arg, 0))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsLocalFunctionOfArenaStages(Expr argument)
    {
        if (!TryResolveLocalStageEntryLabel(argument, out string label))
        {
            return false;
        }

        while (!(KeptOwnersToUnknownCallerEnabled && _keptOwnerContracts.ContainsKey(label))
            && !_freshClosureHandOverLabels.Contains(label)
            && !_tupleResultPartLabels.ContainsKey(label)
            && !_wholeResultHandOverLabels.Contains(label))
        {
            if (!TryGetStageReturnedClosureLabel(label, out string next))
            {
                return true;
            }

            label = next;
        }

        return false;
    }

    // A generic function that takes its unknown closures out of a list and puts their results into one
    // (`let recursive walk fs = match fs with | f :: rest -> f(1) :: walk(rest) | [] -> []`): a caller
    // that knows the types offers its list of owners for closures held in an argument as for a
    // closure passed bare, and the function hands it on with the call of itself, or of another such
    // function, whose result is a list of what it cannot name (GRC_NO_OWNERSTHROUGHLISTRESULT).
    private static bool OwnersThroughListResultEnabled
        => UnknownStageArgumentOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_OWNERSTHROUGHLISTRESULT") is null;

    // The call of a function by its name whose result is a value around one of its caller's to know.
    // A function calling itself hands the list on whether or not it met its unknown closure yet. A
    // result open only in what a closure in it takes or performs is no such value: the function
    // knows its layout and offers a list of its own.
    private bool PassesOwnersThroughOpenResult(Expr rootExpr, int argumentCount, TypeRef resultType)
    {
        TypeRef result = Prune(resultType);
        return OwnersThroughListResultEnabled
            && _appliedKeptOwnerContract is null
            && result is TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType
            && ContainsUnresolvedLayoutType(result, [])
            && TryResolveKnownFunctionLabel(rootExpr, out string label)
            && (CalleeMayApplyUnknownStages(rootExpr, argumentCount) || _loweringFunctionLabels.Contains(label));
    }

    private void NoteUnknownStageOwnersOfCall(Expr rootExpr, List<Expr> arguments, int index, TypeRef resultType)
    {
        int argumentCount = arguments.Count;
        bool isLast = index == argumentCount - 1;
        _asksUnknownStageOwners = null;
        _passesUnknownStageOwnersOn = false;
        _stageOwnersAskedBy = null;
        if (!isLast && AsksOwnersOfOpenStageResult(rootExpr, arguments, index, resultType))
        {
            _asksUnknownStageOwners = resultType;
            _stageOwnersAskedBy = arguments;
            return;
        }

        if (!isLast || !UnknownStageOwnerEnabled || !GeneralRcEnabled || _inCoroutineBody)
        {
            return;
        }

        if (Prune(resultType) is TypeRef.TVar
            && CallRoot(rootExpr) is Expr.Var
            && (!TryResolveKnownFunctionLabel(rootExpr, out _) || (UnknownStageArgumentOwnerEnabled && CalleeMayApplyUnknownStages(rootExpr, argumentCount)))
            && _loweringFunctionLabels.TryPeek(out string? current))
        {
            NoteUnknownStageFunction(current);
            _passesUnknownStageOwnersOn = UnknownStageArgumentOwnerEnabled && (argumentCount > 1 || HandsOwnersToSingleApplication(rootExpr)) && _appliedKeptOwnerContract is null;
            return;
        }

        if (PassesOwnersThroughOpenResult(rootExpr, argumentCount, resultType)
            && _loweringFunctionLabels.TryPeek(out string? lowered))
        {
            NoteUnknownStageFunction(lowered);
            _passesUnknownStageOwnersOn = true;
            return;
        }

        if (_unknownStageFunctionLabels.Count > 0
            && _appliedKeptOwnerContract is null
            && TakesUnknownStageOwners(resultType)
            && !HandsNoStageOver(rootExpr, arguments)
            && (CalleeMayApplyUnknownStages(rootExpr, argumentCount)
                || (UnknownStageArgumentOwnerEnabled && argumentCount > 1 && CallRoot(rootExpr) is Expr.Var && !TryResolveKnownFunctionLabel(rootExpr, out _))))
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

    // A function whose result type is not one of its own type variables makes its result itself
    // (`build o lower = (lower(Var(o)), 1)`, `toList map = foldLeft(prepend)([])(map)`), whatever
    // unknown closures it applies on the way: the result is returned as any function's of that type
    // is, and asked for as one an unknown closure made, it was copied once more and the counted
    // original left behind (GRC_NO_OWNRESULTUNASKED).
    private bool BuildsItsOwnResult(Expr rootExpr, int argumentCount)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNRESULTUNASKED") is null
            && SchemeResultType(rootExpr, argumentCount) is { Quantified: false, Type: not TypeRef.TVar };

    // A tuple a function hands on from a closure it cannot name comes back as that closure's own
    // call would return it: counted unless an arena result is asked for.
    private bool RequestsArenaTupleThroughUnknownStages(Expr rootExpr, int argumentCount, TypeRef resultType)
        => UnknownStageOwnerEnabled
            && !BuildsItsOwnResult(rootExpr, argumentCount)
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
            && (!HasFreeTypeVariables(result) || PushesKeptOwnersBehindClosure(result))
            && ((_tcoCtx ?? _generalRcBackEdgeLoop) is null
                || CanArenaReset(result)
                || result is TypeRef.TStr
                || IsGeneralRcValueType(result)
                || (UnknownStageArgumentOwnerEnabled && IsListALoopCopiesOut(result))
                || LoopTakesOwnersBehindClosure(result));
    }

    // A list of scalars or strings, which a call copies onto the reference-counted heap unless the
    // callee owned it: the copy holds nothing of the owners.
    private bool IsListALoopCopiesOut(TypeRef resultType)
        => Prune(resultType) is TypeRef.TList && GetCallCopyOutKind(resultType, out _, out _) == CopyOutKind.List;

    // A library function called by its qualified name (`Ashes.Collection.List.map(make)(xs)`) hands
    // its caller's list on as it does called through an import (GRC_NO_LIBRARYSTAGEOWNERS).
    private bool TryResolveStageApplyingLabel(Expr rootExpr, out string label)
        => TryResolveKnownFunctionLabel(rootExpr, out label)
            || (rootExpr is Expr.QualifiedVar qualified
                && Environment.GetEnvironmentVariable("GRC_NO_LIBRARYSTAGEOWNERS") is null
                && TryGetLibraryBindingName(qualified, out string bindingName)
                && TryResolveKnownFunctionLabel(bindingName, out label));

    private bool CalleeMayApplyUnknownStages(Expr rootExpr, int argumentCount)
    {
        if (!TryResolveStageApplyingLabel(rootExpr, out string label))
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
            && !BuildsItsOwnResult(rootExpr, argumentCount)
            && Prune(resultType) is TypeRef.TList
            && GetCallCopyOutKind(resultType, out _, out _) == CopyOutKind.List
            && CalleeMayApplyUnknownStages(rootExpr, argumentCount)
            && !IsDirectRuntimeManagedFunctionCall(rootExpr, argumentCount, resultType);

    // The ownership word asking for the stages: with the cell a parts request already made, whose
    // second word is emptied, or with one of its own.
    private int EmitUnknownStageOwnersRequest(int ownershipWordTemp, int callTemp, int sharedCellTemp)
    {
        bool passesOn = _passesUnknownStageOwnersOn;
        _passesUnknownStageOwnersOn = false;
        if (_asksUnknownStageOwners is not { } resultType)
        {
            return !passesOn
                ? ownershipWordTemp
                : sharedCellTemp < 0
                    ? EmitCallerOwnersRequestPassedOn(ownershipWordTemp)
                    : EmitOwnersRequestIntoOwnCell(ownershipWordTemp, sharedCellTemp);
        }

        _asksUnknownStageOwners = null;
        _asksForUnknownStageOwners = true;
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

    // The caller's request for the owners alone, its bit and the cell's address, joined to a call of
    // a closure this function cannot name (`let twice f g n = (f(g)(n), f(g)(n + 1))`): the callee
    // pushes onto the caller's list, whether or not its result is returned as it is. A word the
    // caller's whole request is joined to afterwards already holds the same address.
    private int EmitCallerOwnersRequestPassedOn(int ownershipWordTemp)
    {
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
        int keptBitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(keptBitsTemp, UnknownStageOwnersRequestBit | TupleResultPartsMaskAddressBits));
        int requestTemp = NewTemp();
        Emit(new IrInst.AndInt(requestTemp, callerWordTemp, keptBitsTemp));
        int passedTemp = NewTemp();
        Emit(new IrInst.MulInt(passedTemp, requestTemp, askedTemp));
        if (ownershipWordTemp < 0)
        {
            return passedTemp;
        }

        int wordTemp = NewTemp();
        Emit(new IrInst.OrInt(wordTemp, passedTemp, ownershipWordTemp));
        return wordTemp;
    }

    // A call with a cell of its own cannot carry the caller's address: it asks for the owners with
    // its own cell when the caller asked, and hands the list it gets on.
    private int EmitOwnersRequestIntoOwnCell(int ownershipWordTemp, int cellTemp)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, zeroTemp));
        int callerWordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(callerWordTemp));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, UnknownStageOwnersRequestBit));
        int requestedTemp = NewTemp();
        Emit(new IrInst.AndInt(requestedTemp, callerWordTemp, bitTemp));
        int wordTemp = NewTemp();
        Emit(new IrInst.OrInt(wordTemp, requestedTemp, ownershipWordTemp));
        _ownersHandedOnFrom = cellTemp;
        _ownersHandedOnCells.Add((_inst, cellTemp));
        return wordTemp;
    }

    // The cells of calls that hand their caller's request for owners on, by function body.
    private readonly List<(List<IrInst> Body, int Cell)> _ownersHandedOnCells = [];

    // After such a call: the owners written into its own cell, only when the caller asked, are
    // pushed onto the caller's list as one owner.
    private void HandOwnersOfOwnCellOn()
    {
        if (_ownersHandedOnFrom is not { } cellTemp)
        {
            return;
        }

        _ownersHandedOnFrom = null;
        MoveRestoredHandOverMaskCellToStack(cellTemp);
        string doneLabel = NewLabel("unknown_stage_owners_not_handed_on");
        int ownersTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(ownersTemp, cellTemp, 8));
        EmitSkipUnlessReferenceCounted(ownersTemp, doneLabel);
        EmitUnknownOwnerPush(EmitOwningClosure(ownersTemp, UnknownStageOwnersType));
        Emit(new IrInst.Label(doneLabel));
    }

    private int? _ownersHandedOnFrom;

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
        int askedByCallerTemp = askedTemp;
        StageOwnedHere? ownedHere = ReserveStageOwnedHere();
        if (ownedHere is { } reserved)
        {
            askedTemp = NewTemp();
            Emit(new IrInst.OrInt(askedTemp, askedByCallerTemp, reserved.RequestTemp));
        }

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
        EmitUnknownStagePush(target, maskCellTemp, askedByCallerTemp, ownedHere);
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
    // handed over only when it was asked for whole, so the caller's word holds the cell, or this
    // function asked for itself and keeps the stage in its slot.
    private void EmitUnknownStagePush(int stageTemp, int maskCellTemp, int askedByCallerTemp, StageOwnedHere? ownedHere)
    {
        string doneLabel = NewLabel("unknown_stage_owner_none");
        EmitJumpUnlessMaskBit(EmitHandOverMaskLoad(maskCellTemp), WholeResultHandedOverBit, doneLabel);
        EmitSkipUnlessReferenceCounted(stageTemp, doneLabel);
        if (ownedHere is { } owned)
        {
            string callersLabel = NewLabel("unknown_stage_owner_caller");
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int unaskedTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(unaskedTemp, askedByCallerTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(unaskedTemp, callersLabel));
            Emit(new IrInst.StoreLocal(owned.Slot, stageTemp));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(callersLabel));
        }

        EmitUnknownOwnerPush(stageTemp);
        NoteStageOwnedHere(ownedHere, stageTemp);
        Emit(new IrInst.Label(doneLabel));
    }

    private static bool UnknownStageArgumentOwnerEnabled
        => UnknownStageOwnerEnabled
            && ErasedKeptOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNSTAGEARGUMENTOWNER") is null;

    // At the return of a function whose result type is its caller's to know (`let inner g n =
    // g([num(n)])(100)`): the owned values the result may point into, the list built for the
    // argument here, are pushed onto the same list, each inside a closure that owns it. A caller
    // naming the function could learn that its result holds nothing of them; one calling it through
    // another function (`let outer f g n = f(g)(n)`) could not. A value that is the result itself
    // stays where it is, for the hand-over of the whole result
    // (GRC_NO_UNKNOWNSTAGEARGUMENTOWNER).
    private void PushKeptOwnersBesideUnknownStages(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        if (!UnknownStageArgumentOwnerEnabled
            || inLoop
            || _inCoroutineBody
            || Prune(resultType) is not TypeRef.TVar)
        {
            return;
        }

        List<GeneralRcOwnedSlot> pushed = [.. kept.Where(owned => IsPlainSlotBehindArenaResult(owned)
            && !owned.Predecessor
            && !ContainsUnresolvedLayoutType(owned.Type, []))];
        if (pushed.Count == 0)
        {
            return;
        }

        _keptOwnerPushingLabels.UnionWith(_loweringFunctionLabels);

        string skipLabel = NewLabel("unknown_stage_argument_owners_not_requested");
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        EmitJumpUnlessMaskBit(wordTemp, UnknownStageOwnersRequestBit, skipLabel);
        foreach (GeneralRcOwnedSlot owned in pushed)
        {
            string absentLabel = NewLabel("unknown_stage_argument_owner_none");
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
            int otherTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(otherTemp, valueTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(otherTemp, absentLabel));
            EmitSkipUnlessReferenceCounted(valueTemp, absentLabel);
            EmitUnknownOwnerPush(EmitOwningClosure(valueTemp, owned.Type));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            Emit(new IrInst.Label(absentLabel));
        }

        Emit(new IrInst.Label(skipLabel));
    }

    // A counted closure pushed onto the list in the caller's cell, whose word asked for the owners.
    private void EmitUnknownOwnerPush(int stageTemp)
    {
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
    }

    // Once the call is finished: a scalar, or a result this function owns a counted copy of, holds
    // nothing of the stages, and their list is released at once; behind any other result it is kept
    // as the owners a callee hands over are.
    private void ReceiveUnknownStageOwners(int resultTemp)
    {
        HandOwnersOfOwnCellOn();
        if (_unknownStageOwnersRequest is not var (cellTemp, callTemp, resultType))
        {
            return;
        }

        _unknownStageOwnersRequest = null;
        MoveRestoredHandOverMaskCellToStack(cellTemp);
        if (!CanArenaReset(Prune(resultType)) && !IsRuntimeManagedResultTemp(resultTemp))
        {
            // Released at a loop's return, the owners could go while a list the loop kept its
            // results in still reads them: a list left in place keeps them.
            if ((_tcoCtx ?? _generalRcBackEdgeLoop) is not null && IsListALoopCopiesOut(resultType))
            {
                return;
            }

            EmitKeptOwnerReceipt(new KeptOwnerRequest(cellTemp, callTemp, new KeptOwnerContract(0, UnknownStageOwnersType), resultType, []));
            return;
        }

        ReleaseUnknownStageOwners(cellTemp);
    }

    private void ReleaseUnknownStageOwners(int cellTemp)
    {
        string doneLabel = NewLabel("unknown_stage_owners_none");
        int ownersTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(ownersTemp, cellTemp, 8));
        EmitSkipUnlessReferenceCounted(ownersTemp, doneLabel);
        EmitRuntimeManagedChildDrop(ownersTemp, UnknownStageOwnersType);
        Emit(new IrInst.Label(doneLabel));
    }
}
