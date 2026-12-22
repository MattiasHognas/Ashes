using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The hand-over of the owners an arena result borrows. A function whose result can hold a value
/// of a non-regular type returns it as an arena value, which owns nothing; when that result still
/// points into the call results the function kept until its return (a loop state borrowing a part
/// of each iteration's call result), the list keeping them cannot be released behind it, and no
/// caller knows it. A caller that names the function asks for the list: it passes, through bit 2
/// of the hidden ownership word, the address of a two-word arena cell holding the accept word and
/// the function's own identity. The function, finding both, writes the kept owners into the second
/// word and gives them up. The caller keeps them like a call result of its own that an arena value
/// borrows: until it returns, released there unless its own result reaches the call's.
/// </summary>
public sealed partial class Lowering
{
    private static bool KeptOwnerHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERHANDOVER") is null;

    // The first word of a request cell that has a second word: no hand-over mask sets this bit, and
    // a cell asking only for a tuple's parts starts cleared.
    private const long KeptOwnerAcceptWord = 1L << 57;

    // What a function hands over: its identity (odd, so never a cell's address) and the type of the
    // value holding the kept owners.
    private sealed record KeptOwnerContract(long Identity, TypeRef BagType);

    // The request of the application being lowered: its cell, the call's result and its type, the
    // contract, and the parts of the result the callee may hand over beside the owners.
    private sealed record KeptOwnerRequest(int CellTemp, int CallTemp, KeptOwnerContract Contract, TypeRef ResultType, int[] Parts);

    private readonly Dictionary<string, KeptOwnerContract> _keptOwnerContracts = new(StringComparer.Ordinal);

    private (KeptOwnerContract Contract, TypeRef ResultType)? _appliedKeptOwnerContract;

    private KeptOwnerRequest? _keptOwnerRequest;

    // The contract of the function a call applies its last argument to, when the call can keep
    // what the function hands over.
    private KeptOwnerContract? KeptOwnerContractOf(Expr rootExpr, int argumentCount, TypeRef resultType)
    {
        if (!KeptOwnerHandOverEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _keptOwnerContracts.Count == 0
            || !(ReachesNonRegularType(resultType) || IsDeclinedClosureResultType(resultType))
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

        return _keptOwnerContracts.GetValueOrDefault(label);
    }

    // The ownership word of a call asking for the kept owners: the cell's address under the request
    // bit, beside whatever the call already passes.
    private int EmitKeptOwnerRequestWord(int ownershipWordTemp, KeptOwnerContract contract, out int cellTemp)
    {
        cellTemp = EmitKeptOwnerCell(contract);
        int requestTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestTemp, TupleResultPartsRequestBit));
        int requestWordTemp = NewTemp();
        Emit(new IrInst.OrInt(requestWordTemp, requestTemp, cellTemp));
        if (ownershipWordTemp < 0)
        {
            return requestWordTemp;
        }

        int wordTemp = NewTemp();
        Emit(new IrInst.OrInt(wordTemp, requestWordTemp, ownershipWordTemp));
        return wordTemp;
    }

    // The request cell: the accept word, then the identity of the function asked.
    private int EmitKeptOwnerCell(KeptOwnerContract contract)
    {
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16));
        int acceptTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(acceptTemp, KeptOwnerAcceptWord));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, acceptTemp));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, contract.Identity));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, identityTemp));
        return cellTemp;
    }

    // Notes the contract of the callee the application of argument `index` may ask, and answers
    // the argument's position in the callee's summary.
    private int NotingKeptOwnerContract(Expr rootExpr, List<Expr> arguments, int index, TypeRef resultType)
    {
        _appliedKeptOwnerContract = index == arguments.Count - 1 && KeptOwnerContractOf(rootExpr, arguments.Count, resultType) is { } contract
            ? (contract, resultType)
            : null;
        return SummaryParameterIndex(arguments, index);
    }

    /// <summary>
    /// After the call is finished: the kept owners the callee wrote into the request cell are
    /// pushed onto a list of this function's own, released at its return unless its result reaches
    /// the call's result. A cell still holding the identity was answered by no one.
    /// </summary>
    private (int, TypeRef) ReceiveKeptOwners((int, TypeRef) result)
    {
        KeptOwnerRequest? request = _keptOwnerRequest;
        _keptOwnerRequest = null;
        if (request is null)
        {
            return result;
        }

        MoveRestoredHandOverMaskCellToStack(request.CellTemp);
        EmitKeptOwnerReceipt(request);
        ReceivePartsBesideKeptOwners(request);
        return result;
    }

    private void EmitKeptOwnerReceipt(KeptOwnerRequest request)
    {
        string doneLabel = NewLabel("kept_owners_none");
        int bagTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(bagTemp, request.CellTemp, 8));
        int identityTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(identityTemp, request.Contract.Identity));
        int answeredTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(answeredTemp, bagTemp, identityTemp));
        Emit(new IrInst.JumpIfFalse(answeredTemp, doneLabel));
        EmitSkipUnlessReferenceCounted(bagTemp, doneLabel);
        int keptSlot = NewLocal();
        TypeRef keptType = request.Contract.BagType;
        int keptTemp = bagTemp;
        if (_tcoCtx is not null)
        {
            // A loop runs the call once per iteration: each answer is pushed onto a list.
            keptType = new TypeRef.TList(keptType);
            int previousTemp = NewTemp();
            Emit(new IrInst.LoadLocal(previousTemp, keptSlot));
            keptTemp = NewTemp();
            Emit(new IrInst.Alloc(keptTemp, 16, RuntimeManaged: true));
            Emit(new IrInst.StoreMemOffset(keptTemp, 0, bagTemp));
            Emit(new IrInst.StoreMemOffset(keptTemp, 8, previousTemp));
        }

        Emit(new IrInst.StoreLocal(keptSlot, keptTemp));
        Emit(new IrInst.Label(doneLabel));
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            keptSlot,
            keptType,
            Loop: null,
            Branches: [],
            HandedOwnersOf: request.CallTemp));
    }

    /// <summary>
    /// At the return of a function whose arena result keeps the lists of its kept call results
    /// from release: when the caller asked for them, they are written into its request cell and the
    /// slots cleared; any other caller leaves them where they were.
    /// </summary>
    private void HandOverKeptOwners(string label, TypeRef resultType, List<GeneralRcOwnedSlot> kept)
    {
        if (!KeptOwnerHandOverEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody)
        {
            return;
        }

        if (!ReachesNonRegularType(resultType))
        {
            if (!IsDeclinedClosureResultType(resultType))
            {
                return;
            }

            // Behind a closure of a declined type only the owners kept or received for one.
            kept = kept.FindAll(owned => owned.HandedOwnersOf >= 0);
        }

        List<GeneralRcOwnedSlot> lists = [.. kept.Where(owned => (owned.KeptOf >= 0 || owned.HandedOwnersOf >= 0 || IsPlainSlotBehindArenaResult(owned)) && (IsGeneralRcValueType(owned.Type) || IsOwnerListBehindArenaValue(owned)))];
        if (lists.Count == 0)
        {
            return;
        }

        TypeRef bagType = lists.Count == 1 ? HandedOwnerType(lists[0]) : new TypeRef.TTuple([.. lists.Select(HandedOwnerType)]);
        if (!_keptOwnerContracts.TryGetValue(label, out KeptOwnerContract? contract))
        {
            contract = new KeptOwnerContract((2L * (_keptOwnerContracts.Count + 1)) + 1, bagType);
            _keptOwnerContracts[label] = contract;
        }

        string skipLabel = NewLabel("kept_owners_not_requested");
        int cellTemp = EmitKeptOwnerRequestCell(contract, skipLabel);
        int[] valueTemps = [.. lists.Select(EmitHandedOwnerValue)];
        int bagTemp = valueTemps[0];
        if (valueTemps.Length > 1)
        {
            bagTemp = NewTemp();
            Emit(new IrInst.Alloc(bagTemp, valueTemps.Length * 8, RuntimeManaged: true));
            for (int i = 0; i < valueTemps.Length; i++)
            {
                Emit(new IrInst.StoreMemOffset(bagTemp, i * 8, valueTemps[i]));
            }
        }

        Emit(new IrInst.StoreMemOffset(cellTemp, 8, bagTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        foreach (GeneralRcOwnedSlot owned in lists)
        {
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        }

        Emit(new IrInst.Label(skipLabel));
    }

    // The caller's request cell, read out of the ownership word; jumps to the label unless the
    // request bit is set, the cell starts with the accept word and its second word still names
    // this function.
    private int EmitKeptOwnerRequestCell(KeptOwnerContract contract, string skipLabel)
    {
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        int requestBitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestBitTemp, TupleResultPartsRequestBit));
        int requestedBitsTemp = NewTemp();
        Emit(new IrInst.AndInt(requestedBitsTemp, wordTemp, requestBitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int requestedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(requestedTemp, requestedBitsTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(requestedTemp, skipLabel));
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
        return cellTemp;
    }
}
