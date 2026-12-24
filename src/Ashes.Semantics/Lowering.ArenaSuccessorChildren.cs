using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArenaSuccessorChildCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCHILDCOPY") is null;

    // The depth of constructor argument lists being lowered: a child is recorded only for the
    // constructor a tail self-call's argument is itself, never for one nested inside it.
    private int _constructorArgumentDepth;

    // While a tail self-call's argument is lowered: the references its constructor retained for the
    // transfer out of an iteration-local owner, with the field each one is stored in.
    private List<(int FieldIndex, int Temp, TypeRef Type)>? _transferDuplicatedChildren;

    // Per function body, the arena constructor successors of tail self-calls and the transfer
    // references their fields hold.
    private readonly Dictionary<List<IrInst>, Dictionary<int, IReadOnlyList<(int FieldIndex, int Temp, TypeRef Type)>>>
        _transferDuplicatedChildrenByBody = new(ReferenceEqualityComparer.Instance);

    private void RecordTransferDuplicatedChild(int fieldIndex, int borrowedTemp, int retainedTemp, TypeRef type)
    {
        if (fieldIndex >= 0
            && retainedTemp != borrowedTemp
            && _constructorArgumentDepth == 1
            && _transferDuplicatedChildren is { } children)
        {
            children.Add((fieldIndex, retainedTemp, Prune(type)));
        }
    }

    // Opens the collection for one tail self-call argument; the previous collector is returned so a
    // nested call's argument restores it.
    private (List<(int FieldIndex, int Temp, TypeRef Type)>? Children, int Depth) BeginTransferDuplicatedChildren()
    {
        var outer = (_transferDuplicatedChildren, _constructorArgumentDepth);
        _transferDuplicatedChildren = ArenaSuccessorChildCopyEnabled && GeneralRcEnabled ? [] : null;
        _constructorArgumentDepth = 0;
        return outer;
    }

    // Closes the collection: the children are kept for the successor only when it is the arena cell
    // its constructor allocated.
    private void EndTransferDuplicatedChildren((List<(int FieldIndex, int Temp, TypeRef Type)>? Children, int Depth) outer, int successorTemp)
    {
        if (_transferDuplicatedChildren is { Count: > 0 } children
            && _inst.FindLast(instruction => instruction is IrInst.AllocAdt { } alloc && alloc.Target == successorTemp)
                is IrInst.AllocAdt { RuntimeManaged: false } cell)
        {
            if (!_transferDuplicatedChildrenByBody.TryGetValue(_inst, out var bySuccessor))
            {
                bySuccessor = [];
                _transferDuplicatedChildrenByBody[_inst] = bySuccessor;
            }

            (int FieldIndex, int Temp, TypeRef Type)[] held = [.. children];
            bySuccessor[successorTemp] = held;
            if (cell.Tagless)
            {
                _taglessTransferCells.Add(held);
            }
        }

        _transferDuplicatedChildren = outer.Children;
        _constructorArgumentDepth = outer.Depth;
    }

    // A transfer reference an owned slot took (the field of a cell replacing a loop parameter, read
    // out of a matched list or pair: `match w with | s :: js -> loop(i + 1)(n)(Name(s))`) is the
    // slot's to release. Left recorded, the back edge released it behind an arena copy as well, and
    // the slot's earlier value was released a second time one turn later
    // (GRC_NO_SLOTHELDTRANSFERCHILD).
    private void WithdrawTransferDuplicatedChild(int retainedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SLOTHELDTRANSFERCHILD") is null)
        {
            _transferDuplicatedChildren?.RemoveAll(child => child.Temp == retainedTemp);
        }
    }

    private IReadOnlyList<(int FieldIndex, int Temp, TypeRef Type)> TransferDuplicatedChildrenOf(int successorTemp)
        => _transferDuplicatedChildrenByBody.TryGetValue(_inst, out var bySuccessor)
            && bySuccessor.TryGetValue(successorTemp, out var children)
                ? children
                : [];

    /// <summary>
    /// A back edge that keeps the iteration's arena hands an arena parameter a constructor cell built
    /// for it, whose fields hold references retained for the transfer out of an owner the iteration
    /// releases (`Some(label)` of a label bound out of a call's result). The arena cell releases
    /// nothing and neither does the parameter, so each such field takes an arena copy of its value,
    /// stored back into the cell, and the retained reference is released after the copy. The copy
    /// lives as long as the loop's arena does, which no reset on this edge shortens.
    /// </summary>
    private void CopyTransferDuplicatedChildrenIntoArena(PendingTcoReset info)
    {
        for (int i = 0; i < info.TransferDuplicatedChildren.Length && i < info.ParamSlots.Length; i++)
        {
            if (info.ParamPlacements[i]?.Representation == TcoPlacementRepresentation.RuntimeRc
                || info.TransferDuplicatedChildren[i].Count == 0)
            {
                continue;
            }

            bool fromCell = Environment.GetEnvironmentVariable("GRC_NO_TRANSFERCHILDREADFROMCELL") is null;
            bool tagless = fromCell && _taglessTransferCells.Contains(info.TransferDuplicatedChildren[i]);
            foreach ((int fieldIndex, int temp, TypeRef type) in info.TransferDuplicatedChildren[i])
            {
                if (info.ParkedTransferChildren.Contains(temp))
                {
                    string emptyLabel = NewLabel("transfer_child_not_counted");
                    EmitSkipUnlessReferenceCounted(temp, emptyLabel);
                    EmitRuntimeManagedChildDrop(temp, Prune(type));
                    Emit(new IrInst.Label(emptyLabel));
                    continue;
                }

                if (CanArenaReset(Prune(type))
                    || ContainsUnresolvedLayoutType(Prune(type), [])
                    || !HasBoundedCopy(type, []))
                {
                    continue;
                }

                int copiedTemp = EmitArenaCopyOfReferenceCounted(
                    fromCell ? LoadTransferChild(info.ArgTemps[i], fieldIndex, tagless) : temp,
                    Prune(type),
                    releasesSource: true);
                Emit(new IrInst.SetAdtField(info.ArgTemps[i], fieldIndex, copiedTemp, tagless));
            }
        }
    }

    // The children lists of cells without a tag word (a record's), whose fields start at the cell.
    private readonly HashSet<IReadOnlyList<(int FieldIndex, int Temp, TypeRef Type)>> _taglessTransferCells = new(ReferenceEqualityComparer.Instance);

    // The field as the cell holds it: another rule may have stored a copy there in the place of the
    // reference, and released that one (`match w with | s :: js -> loop(i + 1)(n)(Run(name = s, go =
    // st.go, ..))`, the copy a cell kept beside the state gets). Read from the reference, the back edge
    // copied and released a text already gone; and written without regard to the missing tag word, a
    // record's copy landed one field further on (GRC_NO_TRANSFERCHILDREADFROMCELL).
    private int LoadTransferChild(int cellTemp, int fieldIndex, bool tagless)
    {
        int fieldTemp = NewTemp();
        Emit(new IrInst.GetAdtField(fieldTemp, cellTemp, fieldIndex, tagless));
        return fieldTemp;
    }

    // A list such a cell took out of what the round matched (`match ls(i) with | s :: js -> loop(i +
    // 1)(n)(Run(name = "p", go = .., jobs = js))`) has no copy of bounded size, and its reference was
    // nobody's. At the self call a second one goes onto the list the function releases when the loop
    // returns, or hands over with a result that reaches it, and the back edge releases the round's
    // own: one list cell a round, and no copy (GRC_NO_TRANSFERCHILDPARKED).
    private IReadOnlySet<int> ParkTransferChildrenOfSuccessors(TcoContext tco, int[] successorTemps)
    {
        HashSet<int> parked = [];
        if (!GeneralRcEnabled || _inCoroutineBody || Environment.GetEnvironmentVariable("GRC_NO_TRANSFERCHILDPARKED") is not null)
        {
            return parked;
        }

        for (int i = 0; i < successorTemps.Length && i < tco.ParamSlots.Count; i++)
        {
            if (tco.ParamPlacements[tco.ParamSlots[i]].Current?.Representation == TcoPlacementRepresentation.RuntimeRc)
            {
                continue;
            }

            foreach ((_, int temp, TypeRef type) in TransferDuplicatedChildrenOf(successorTemps[i]))
            {
                if (type is not TypeRef.TList
                    || ContainsUnresolvedLayoutType(type, [])
                    || !IsGeneralRcAdmissible(type)
                    || !TakesReferenceForCell(temp)
                    || StoredIntoOwnedSlot(temp)
                    || UseCountOfTemp(temp) != 1
                    || !parked.Add(temp))
                {
                    continue;
                }

                string emptyLabel = NewLabel("transfer_child_not_counted");
                EmitSkipUnlessReferenceCounted(temp, emptyLabel);
                Emit(new IrInst.RcDup(NewTemp(), temp, RuntimeManaged: true));
                KeepOwnerBehindArenaValue(temp, type, successorTemps[i]);
                _ = _parkedSuccessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
                Emit(new IrInst.Label(emptyLabel));
            }
        }

        return parked;
    }

    private (int Temp, TypeRef Type) LowerTcoArgumentCollectingTransferChildren(
        TcoContext tco,
        int index,
        Expr argument,
        LoweredValueRequest request)
    {
        var outer = BeginTransferDuplicatedChildren();
        (int Temp, TypeRef Type) lowered = LowerTcoArgumentForSlot(tco, index, argument, request);
        EndTransferDuplicatedChildren(outer, lowered.Temp);
        return lowered;
    }
}
