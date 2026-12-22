namespace Ashes.Semantics;

// A let-bound arena cell over a loop parameter that grows across iterations (`let context =
// Context(registry = registry, ..) in drive(grow(registry)(i))(given (k) -> nameOf(context) ..)`)
// captured by a successor closure that stays in the arena, its function type declined by the closure
// data gate. A copy of the cell per iteration would be quadratic (Lowering.ArenaSuccessorCellCapture.cs),
// and the closure, a cell of the chain the loop carries on, owns nothing, so the references the
// cell's constructor retained had no owner and were kept for the rest of the program. They are kept
// on a list beside the loop instead, one cell per iteration: released when the loop returns a value
// that does not reach the cell, and handed to the caller when it returns the chain, as the
// owners behind an arena result of a non-regular type are (Lowering.KeptOwnerHandOver.cs). The caller
// releases them at its own return, unless its result reaches the chain and it hands them on. A
// caller that does not name the loop leaves them unreleased, as before (GRC_NO_SUCCESSORCLOSURECELLOWNERS).
public sealed partial class Lowering
{
    private static bool SuccessorClosureCellOwnersEnabled
        => CapturedArenaCellRetainRuleEnabled
            && KeptOwnerHandOverEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCLOSURECELLOWNERS") is null;

    // A retain of a cell and the slot of the list that keeps it.
    private sealed record KeptCellRetain(int Temp, int Slot);

    // A function type whose closures stay in the arena, or a list of them: its values own nothing, so
    // the owners they borrow are handed over beside them. The first lowering, kept when the second
    // admits no function type, has no label facts and declines every one.
    private bool IsDeclinedClosureResultType(TypeRef type)
        => SuccessorClosureCellOwnersEnabled
            && !_collectInferredTraitElaboration
            && (Prune(type) is TypeRef.TList list ? ResolveTypeDeep(list.Element) : ResolveTypeDeep(type)) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && !ContainsUnresolvedLayoutType(function, [])
            && !IsClosureTypeAdmitted(function);

    // The call being emitted that asks for its closure result whole and for the owners behind it.
    private (int CallTemp, KeptOwnerContract Contract, TypeRef ResultType)? _keptOwnersBesideClosureResult;

    // A call asking whether its closure result is handed over whole passes a cell of its own, and the
    // ownership word has room for one. The owners' cell serves both: the callee reads the accept
    // word and writes the owners first, then its whole-result mask over the accept word, a bit no
    // mask sets.
    private void AskForKeptOwnersBesideClosureResult(int callTemp, (KeptOwnerContract Contract, TypeRef ResultType)? asked)
        => _keptOwnersBesideClosureResult = asked is { } owners && IsDeclinedClosureResultType(owners.ResultType)
            ? (callTemp, owners.Contract, owners.ResultType)
            : null;

    private int EmitKeptOwnerCellBesideClosureResult()
    {
        if (_keptOwnersBesideClosureResult is not { } asked)
        {
            return -1;
        }

        _keptOwnersBesideClosureResult = null;
        int cellTemp = EmitKeptOwnerCell(asked.Contract);
        _keptOwnerRequest = new KeptOwnerRequest(cellTemp, asked.CallTemp, asked.Contract, asked.ResultType, []);
        return cellTemp;
    }

    // At the tail call, before the function's return is lowered: a list slot for each reference of a
    // cell only this back edge's successor closures capture. The list stays empty when the back edge,
    // emitted later, finds the closures copied and releases the references itself.
    private Dictionary<OwnershipInfo, KeptCellRetain[]> SuccessorClosureCellOwnersAtBackEdge(PendingTcoReset info, TcoContext tco)
    {
        Dictionary<OwnershipInfo, KeptCellRetain[]> kept = new(ReferenceEqualityComparer.Instance);
        if (!SuccessorClosureCellOwnersEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !info.ArgTypes.Any(IsDeclinedClosureResultType))
        {
            return kept;
        }

        foreach (OwnershipInfo owned in info.ReleasableCapturedArenaCellOwners)
        {
            int cellTemp = StoredCellTemp(owned.Slot);
            if (cellTemp < 0 || owned.ParkedArenaCellRetains is not { } retains)
            {
                continue;
            }

            kept[owned] = [.. retains.Where(IsKeepableCellRetain).Select(retain => KeepCellRetainSlot(retain, cellTemp))];
        }

        return kept;
    }

    private KeptCellRetain KeepCellRetainSlot((int Temp, TypeRef Type) retain, int cellTemp)
    {
        int slot = NewLocal();
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            slot,
            new TypeRef.TList(Prune(retain.Type)),
            Loop: null,
            Branches: [],
            HandedOwnersOf: cellTemp));
        return new KeptCellRetain(retain.Temp, slot);
    }

    // A retain taken on every path to the back edge: one behind a run-time test may be an earlier
    // iteration's when this one skipped it.
    private bool IsKeepableCellRetain((int Temp, TypeRef Type) retain)
    {
        TypeRef type = Prune(retain.Type);
        int index = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } duplicate && duplicate.Target == retain.Temp);
        return index > 0
            && _inst[index - 1] is not IrInst.JumpIfFalse
            && type is TypeRef.TNamedType or TypeRef.TList or TypeRef.TTuple or TypeRef.TStr
            && !ContainsUnresolvedLayoutType(type, []);
    }

    // The arena cell a let slot was stored from once; -1 otherwise.
    private int StoredCellTemp(int slot)
        => _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList() is [{ Source: int source }]
            ? source
            : -1;

    // At the back edge, when nothing copied the closures: the references go onto their lists. The
    // back edges are emitted after the whole body is lowered, so the loop's result type is known.
    private void EmitSuccessorClosureCellOwnerPushes(PendingTcoReset info, OwnershipInfo owned)
    {
        if (!info.SuccessorClosureCellOwners.TryGetValue(owned, out KeptCellRetain[]? kept)
            || info.Tco.ResultType is not { } resultType
            || !(IsDeclinedClosureResultType(resultType) || Prune(resultType) is TypeRef.TStr || CanArenaReset(Prune(resultType))))
        {
            return;
        }

        foreach (KeptCellRetain retain in kept)
        {
            EmitOwnerListPush(retain.Temp, retain.Slot);
        }
    }

    private void EmitOwnerListPush(int ownerTemp, int listSlot)
    {
        string doneLabel = NewLabel("successor_cell_owner_none");
        EmitSkipUnlessReferenceCounted(ownerTemp, doneLabel);
        int previousTemp = NewTemp();
        Emit(new IrInst.LoadLocal(previousTemp, listSlot));
        int keptTemp = NewTemp();
        Emit(new IrInst.Alloc(keptTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(keptTemp, 0, ownerTemp));
        Emit(new IrInst.StoreMemOffset(keptTemp, 8, previousTemp));
        Emit(new IrInst.StoreLocal(listSlot, keptTemp));
        Emit(new IrInst.Label(doneLabel));
    }
}
