using Ashes.Frontend;

namespace Ashes.Semantics;

// The owner of a stage a generic function applied without knowing it (`let use g = g(xs)(0)`). The
// result may point into the stage, so the function can neither release it nor, when the stage
// captures a list or a map, take it as an arena copy (Lowering.UnknownCallerStageArenaCopy.cs). A
// caller that names the function and knows the result's type can: once its result is settled,
// nothing reads the stage. Such a caller passes a request cell naming the function, as one asking
// for kept owners does (Lowering.KeptOwnerHandOver.cs); the function then takes the stage whole and
// writes it into the cell as a list of one, and the caller releases the list: behind a scalar result at
// once, and otherwise when it returns, unless its own result reaches the call's. Without such a
// request the stage is asked for as an arena value, as before (GRC_NO_UNKNOWNSTAGEOWNER).
public sealed partial class Lowering
{
    private static bool UnknownStageOwnerEnabled
        => UnknownCallerStageCopyEnabled
            && KeptOwnerHandOverEnabled
            && WholeResultHandOverEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNSTAGEOWNER") is null;

    private static readonly TypeRef UnknownStageOwnersType =
        new TypeRef.TList(new TypeRef.TFun(new TypeRef.TInt(), new TypeRef.TInt()));

    // Identities of the functions handing such stages on, by label: apart from the kept owners'
    // contracts, whose lists have other types.
    private readonly Dictionary<string, KeptOwnerContract> _unknownStageOwnerContracts = new(StringComparer.Ordinal);

    // Set while the application of a stage before the last to an unknown closure is lowered.
    private bool _unknownStageApplied;

    // The contract of a named function that hands its unknown stages on, for a call whose result is
    // a scalar or a string: neither has parts the callee could hand over through the same cell.
    private KeptOwnerContract? UnknownStageOwnerContractOf(Expr rootExpr, int argumentCount, TypeRef resultType)
    {
        if (!UnknownStageOwnerEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _unknownStageOwnerContracts.Count == 0
            || !(CanArenaReset(Prune(resultType)) || Prune(resultType) is TypeRef.TStr)
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return null;
        }

        for (int i = 1; i < argumentCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return null;
            }

            label = nextLabel;
        }

        return _unknownStageOwnerContracts.GetValueOrDefault(label);
    }

    // The application of an unknown closure to an argument before the last: asked for whole when
    // this function's caller takes the stage, and as an arena value otherwise.
    private bool TryEmitUnknownStageCall(int target, int closureTemp, int argumentTemp, bool borrowsArgument, int ownershipWordTemp)
    {
        bool applied = _unknownStageApplied;
        _unknownStageApplied = false;
        if (!applied
            || !UnknownStageOwnerEnabled
            || _tcoCtx is not null
            || _collectInferredTraitElaboration
            || !_loweringFunctionLabels.TryPeek(out string? label))
        {
            return false;
        }

        if (!_unknownStageOwnerContracts.TryGetValue(label, out KeptOwnerContract? contract))
        {
            contract = new KeptOwnerContract((1L << 40) + (2L * _unknownStageOwnerContracts.Count) + 1, UnknownStageOwnersType);
            _unknownStageOwnerContracts[label] = contract;
        }

        int cellSlot = EmitUnknownStageOwnerCell(contract);
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, cellSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int askedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(askedTemp, cellTemp, zeroTemp));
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
        EmitUnknownStagePush(target, cellTemp, maskCellTemp);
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

    // The slot holding the caller's request cell while it names this function; 0 for any other
    // caller, and once an earlier stage of this call was written into it, whose followers are asked
    // for as arena values.
    private int EmitUnknownStageOwnerCell(KeptOwnerContract contract)
    {
        int cellSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(cellSlot, zeroTemp));
        string skipLabel = NewLabel("unknown_stage_owner_not_requested");
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        EmitJumpUnlessMaskBit(wordTemp, TupleResultPartsRequestBit, skipLabel);
        int addressBitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(addressBitsTemp, TupleResultPartsMaskAddressBits));
        int cellTemp = NewTemp();
        Emit(new IrInst.AndInt(cellTemp, wordTemp, addressBitsTemp));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, cellTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        int firstTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(firstTemp, cellTemp, 0));
        int acceptTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(acceptTemp, KeptOwnerAcceptWord));
        int acceptsTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(acceptsTemp, firstTemp, acceptTemp));
        Emit(new IrInst.JumpIfFalse(acceptsTemp, skipLabel));
        int namedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(namedTemp, cellTemp, 8));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, contract.Identity));
        int mineTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(mineTemp, namedTemp, identityTemp));
        Emit(new IrInst.JumpIfFalse(mineTemp, skipLabel));
        Emit(new IrInst.StoreLocal(cellSlot, cellTemp));
        Emit(new IrInst.Label(skipLabel));
        return cellSlot;
    }

    // The stage handed over, written into the caller's cell as a list of one: the caller owns it.
    private void EmitUnknownStagePush(int stageTemp, int cellTemp, int maskCellTemp)
    {
        string doneLabel = NewLabel("unknown_stage_owner_none");
        EmitJumpUnlessMaskBit(EmitHandOverMaskLoad(maskCellTemp), WholeResultHandedOverBit, doneLabel);
        EmitSkipUnlessReferenceCounted(stageTemp, doneLabel);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int ownersTemp = NewTemp();
        Emit(new IrInst.Alloc(ownersTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(ownersTemp, 0, stageTemp));
        Emit(new IrInst.StoreMemOffset(ownersTemp, 8, zeroTemp));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, ownersTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    // Behind a scalar result nothing reads the stages: their list is released at once, so a loop
    // calling such a function holds none of an earlier iteration's.
    private bool ReleaseUnknownStageOwnersAtOnce(KeptOwnerRequest request)
    {
        if (!ReferenceEquals(request.Contract.BagType, UnknownStageOwnersType) || !CanArenaReset(Prune(request.ResultType)))
        {
            return false;
        }

        string doneLabel = NewLabel("unknown_stage_owners_none");
        int ownersTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(ownersTemp, request.CellTemp, 8));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, request.Contract.Identity));
        int answeredTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(answeredTemp, ownersTemp, identityTemp));
        Emit(new IrInst.JumpIfFalse(answeredTemp, doneLabel));
        EmitSkipUnlessReferenceCounted(ownersTemp, doneLabel);
        EmitRuntimeManagedChildDrop(ownersTemp, UnknownStageOwnersType);
        Emit(new IrInst.Label(doneLabel));
        return true;
    }
}
