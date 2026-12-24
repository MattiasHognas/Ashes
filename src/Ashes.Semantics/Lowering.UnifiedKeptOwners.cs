namespace Ashes.Semantics;

/// <summary>
/// One predicate for both sides of the kept-owner hand-over (Lowering.KeptOwnerHandOver.cs): the
/// function that returns an arena value borrowing counted values it owns, and the caller that asks
/// for those owners. A caller asks exactly when the static type of its call's result satisfies the
/// predicate, and a function answers exactly when its own result type does, so no function keeps
/// owners for a caller that never asks and no caller releases a value an unasked result still
/// borrows. The answer is always the same request cell's second word; a caller that cannot name the
/// function receives the erased owner (Lowering.ErasedKeptOwner.cs)
/// (<c>GRC_NO_UNIFIEDKEPTOWNERS</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool UnifiedKeptOwnersEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_UNIFIEDKEPTOWNERS") is null;

    // A list of cells of a type with a function field: a loop's accumulator of such cells stays in
    // the arena, and a cell it holds may be a counted value that shares cells with another (one new
    // cell over a list the loop keeps), which no copy may take and whose owner is a slot of the
    // loop. A tuple holding such a cell, and a value of a non-regular type, answer through the
    // older predicates of ResultHandsKeptOwnersOver; this one adds only what they leave out.
    private bool BorrowsOwnersAsHolderList(TypeRef resultType)
        => UnifiedKeptOwnersEnabled
            && HolderTupleKeptOwnersEnabled
            && !ContainsUnresolvedLayoutType(Prune(resultType), [])
            && HoldsHolderList(resultType, inList: false);

    // The same for a shared value an owned slot of the loop holds: the accumulator keeps it past
    // this iteration, so its reference moves from the slot, which the next iteration stores again,
    // onto the list.
    private void MoveSharedSlotValueBehindAccumulator(GeneralRcOwnedSlot owned, int heldTemp, string sharedLabel, string doneLabel)
    {
        if (!UnifiedKeptOwnersEnabled)
        {
            return;
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(sharedLabel));
        KeepOwnerBehindArenaValue(heldTemp, Prune(owned.Type), heldTemp);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
    }

    // A list of such cells, at any depth of lists, alone or as an element of a tuple.
    private bool HoldsHolderList(TypeRef type, bool inList)
        => Prune(type) switch
        {
            TypeRef.TList list => HoldsHolderList(list.Element, inList: true),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsHolderList(element, inList)),
            TypeRef.TNamedType named => inList && RequestsClosureHolderResult(named),
            _ => false,
        };

    // A pair, a list or a value of a parameterized type (`Some(r)`) holding a closure whose function
    // type the closure data gate declines. Such a closure stays an arena value and borrows what it
    // captured: a cell built over a let-bound list keeps pointing at the list, whose owner is a
    // slot of the function that returns the closure. The slot could not be released behind the
    // result and was left to nobody; it is handed over like the owners a function received for an
    // arena value. A closure that is itself the result has rules of its own
    // (Lowering.ClosureResultKeptOwner.cs) and is not answered for here, and neither is a type with a
    // part whose type nothing says (HasKnownPartsBesideClosures).
    private bool BorrowsOwnersBehindDeclinedClosure(TypeRef resultType)
        => UnifiedKeptOwnersEnabled
            && Prune(resultType) is not TypeRef.TFun
            && HasKnownPartsBesideClosures(resultType)
            && (HoldsDeclinedClosure(resultType) || HoldsMixedHolder(resultType, 0) || HoldsClosureBesideOpenElement(resultType));

    // A user type with a declined closure beside counted fields, as the type itself or inside a
    // list or a pair of it (`[J(name = "d", run = mk(xs))]`, GRC_NO_MIXEDHOLDERINAGGREGATE).
    private bool HoldsMixedHolder(TypeRef type, int depth)
        => depth == 0
            ? RememberedTypeAnswer(TypeQuestion.HoldsMixedHolder, type, static (lowering, asked) => lowering.WalkHoldsMixedHolder(asked, 0))
            : WalkHoldsMixedHolder(type, depth);

    private bool WalkHoldsMixedHolder(TypeRef type, int depth)
        => Prune(type) switch
        {
            TypeRef.TNamedType named => Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCLOSUREINFIELD") is null
                && (HoldsDeclinedClosureBesideCountedFields(named, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance) { named.Symbol })
                    || HoldsMixedHolderAsTypeArgument(named, depth)),
            TypeRef.TList list => MixedHolderInAggregateEnabled(depth) && HoldsMixedHolder(list.Element, depth + 1),
            TypeRef.TTuple tuple => MixedHolderInAggregateEnabled(depth) && tuple.Elements.Any(element => HoldsMixedHolder(element, depth + 1)),
            _ => false,
        };

    // Inside a list or a pair, a value of a parameterized type over such a type (`[Some(Cell(xs))]`
    // with `Cell(List(Str))` beside `Fn(Int -> Int)`) is an arena cell around the holder as the
    // list's cell is: the function's kept slots are handed over behind it the same way
    // (GRC_NO_MIXEDHOLDERASTYPEARGUMENT).
    private bool HoldsMixedHolderAsTypeArgument(TypeRef.TNamedType named, int depth)
        => depth > 0
            && MixedHolderInAggregateEnabled(depth)
            && Environment.GetEnvironmentVariable("GRC_NO_MIXEDHOLDERASTYPEARGUMENT") is null
            && named.TypeArgs.Any(argument => HoldsMixedHolder(argument, depth + 1));

    private static bool MixedHolderInAggregateEnabled(int depth)
        => depth < 4 && Environment.GetEnvironmentVariable("GRC_NO_MIXEDHOLDERINAGGREGATE") is null;

    private bool HoldsDeclinedClosure(TypeRef type)
        => RememberedTypeAnswer(TypeQuestion.HoldsDeclinedClosure, type, static (lowering, asked) =>
            lowering.HoldsDeclinedClosure(asked, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance)));

    // A user type holds one in a constructor's or record's field too (`Holder(mk(xs), 2)`): its
    // arena value stores a counted closure whose copy was declined as a pair does, and before this
    // nobody released it (GRC_NO_DECLINEDCLOSUREINFIELD). A type with a string or a list beside
    // the closure (`Named(Str, Str -> Str)`) is answered for by HoldsMixedHolder instead
    // (GRC_NO_DECLINEDCLOSUREINMIXEDFIELD): its value may be a counted one its caller asks for
    // whole (RequestsClosureHolderResult), which owns what it holds. Where such a type is the
    // result itself, owners are handed over only while the returned value is an arena value at run
    // time (EmitSkipHandOverBehindCountedMixedResult), and of the function's plain slots only its
    // uncopied closures, since another may hold the value itself. Inside a list or a pair the
    // function's kept slots are handed over as for any other result that hands owners on.
    // A type is walked once, so a recursive one ends.
    private bool HoldsDeclinedClosure(TypeRef type, HashSet<TypeSymbol> walked)
        => Prune(type) switch
        {
            TypeRef.TFun function => !IsClosureTypeAdmitted(function),
            TypeRef.TList list => HoldsDeclinedClosure(list.Element, walked),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsDeclinedClosure(element, walked)),
            TypeRef.TNamedType named => named.TypeArgs.Any(argument => HoldsDeclinedClosure(argument, walked))
                || (Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCLOSUREINFIELD") is null
                    && walked.Add(named.Symbol)
                    && HoldsOnlyScalarsAndDeclinedClosures(named, walked)),
            _ => false,
        };

    private bool HoldsDeclinedClosureBesideCountedFields(TypeRef.TNamedType named, HashSet<TypeSymbol> walked, HashSet<TypeSymbol>? outer = null)
    {
        HashSet<TypeSymbol> holders = outer ?? new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance);
        holders.Add(named.Symbol);
        return Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCLOSUREINMIXEDFIELD") is null
            && named.Symbol.Constructors.Any(constructor => Enumerable.Range(0, constructor.Arity)
                .Any(index => HoldsDeclinedClosure(InstantiateConstructorParameterType(constructor, index, named), walked)
                    || HoldsMixedHolderInField(InstantiateConstructorParameterType(constructor, index, named), holders, 0)));
    }

    // A user type whose field holds such a type in turn (`All(List(H), List(Str), List(R))` over
    // `H = Cell(List(Str)) | Fn(Int -> Int)`): its arena value borrows the owners of the counted
    // values its other fields hold just the same, and a function returning one (`All([])([])(
    // [Jobs(names)])`) handed nothing over, so the counted cell was left to nobody
    // (GRC_NO_MIXEDHOLDERINFIELD). A type is walked once.
    private bool HoldsMixedHolderInField(TypeRef fieldType, HashSet<TypeSymbol> holders, int depth)
        => depth < 4
            && Environment.GetEnvironmentVariable("GRC_NO_MIXEDHOLDERINFIELD") is null
            && Prune(fieldType) switch
            {
                TypeRef.TList list => HoldsMixedHolderInField(list.Element, holders, depth + 1),
                TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsMixedHolderInField(element, holders, depth + 1)),
                TypeRef.TNamedType inner => !holders.Contains(inner.Symbol)
                    && HoldsDeclinedClosureBesideCountedFields(inner, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance) { inner.Symbol }, holders),
                _ => false,
            };

    // A user type answered for only through its counted fields beside a closure: of its function's
    // kept slots only the uncopied closures are handed over, since every other slot may hold the
    // counted value itself or a part of it.
    private bool IsMixedHolderResult(TypeRef resultType)
        => !HoldsDeclinedClosure(resultType) && HoldsMixedHolder(resultType, 0);

    // The result of the function whose kept owners are being handed over, set around that call.
    private int _keptOwnerHandOverResultTemp = -1;

    // A user type with counted fields beside its closure: where the returned value is counted, it
    // owns what it holds and may be one of the kept slots itself, so nothing is handed over and
    // the slots stay as they were before such a type was answered for.
    private void EmitSkipHandOverBehindCountedMixedResult(TypeRef resultType, string skipLabel)
    {
        if (!IsMixedHolderResult(resultType) || Prune(resultType) is not TypeRef.TNamedType)
        {
            return;
        }

        if (_keptOwnerHandOverResultTemp < 0)
        {
            Emit(new IrInst.Jump(skipLabel));
            return;
        }

        string arenaLabel = NewLabel("mixed_result_in_arena");
        EmitSkipUnlessReferenceCounted(_keptOwnerHandOverResultTemp, arenaLabel);
        Emit(new IrInst.Jump(skipLabel));
        Emit(new IrInst.Label(arenaLabel));
    }

    private bool HoldsOnlyScalarsAndDeclinedClosures(TypeRef.TNamedType named, HashSet<TypeSymbol> walked)
    {
        bool holdsClosure = false;
        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            for (int index = 0; index < constructor.Arity; index++)
            {
                TypeRef field = Prune(InstantiateConstructorParameterType(constructor, index, named));
                if (CanArenaReset(field))
                {
                    continue;
                }

                if (field is not TypeRef.TFun || !HoldsDeclinedClosure(field, walked))
                {
                    return false;
                }

                holdsClosure = true;
            }
        }

        return holdsClosure;
    }

    // Where a function returns such a result as it was, its independent copy declined (a capture
    // sharing cells with another value is not copied) or not available: the let owners the result's
    // closures borrow were kept past their lets for the rest of the program. Each moves into an
    // owned slot of the function, which the return hands to a caller that asks, in a cell made only
    // then; unasked the owner stays as it was. The let's own slot is read by nothing after the
    // return, and this path is not the one that copied the result and released the owners.
    private void KeepLetOwnersBehindUncopiedResult(List<KeptOwnerAwaitingResultCopy> owners, TypeRef resultType)
    {
        if (owners.Count == 0 || !(BorrowsOwnersBehindDeclinedClosure(resultType) || ReturnsDeclinedClosure(resultType)))
        {
            return;
        }

        foreach (KeptOwnerAwaitingResultCopy entry in owners)
        {
            int ownedSlot = NewLocal();
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, entry.Owner.Slot));
            Emit(new IrInst.StoreLocal(ownedSlot, valueTemp));
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(ownedSlot, Prune(entry.Type), Loop: null, Branches: []));
            _ = _letOwnerSlotsBehindResult.Add((_inst, ownedSlot));
        }
    }

    // A call's counted closure stored in a constructor field or tuple of such a result
    // (`wrap xs = Some(mk(xs))`) is copied into the arena when its label has a copy and the copy is
    // not declined; otherwise the arena value holds the counted closure as it is, and the slot
    // owning it, still set at the return, was released by nobody. It is handed over as a list of
    // the one closure (GRC_NO_UNCOPIEDCLOSUREBEHINDRESULT).
    private bool IsUncopiedClosureBehindDeclinedResult(GeneralRcOwnedSlot owned, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_UNCOPIEDCLOSUREBEHINDRESULT") is null
            && Prune(owned.Type) is TypeRef.TFun
            && IsPlainSlotBehindArenaResult(owned)
            && BorrowsOwnersBehindDeclinedClosure(resultType);

    // A call's closure result handed over whole sits in the slot the hand-over keeps it in
    // (KeepHandedOverClosureResult) and may sit in a second owned slot the constructor storing it
    // made: one reference, two slots. Where both are handed to the caller, the hand-over's slot is
    // emptied when it holds the value of another closure slot handed over, so the caller releases
    // the reference once (GRC_NO_ONEOWNERPERSHAREDCLOSURERESULT).
    private void EmitOneOwnerPerSharedClosureResult(List<GeneralRcOwnedSlot> handed)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ONEOWNERPERSHAREDCLOSURERESULT") is not null)
        {
            return;
        }

        // Two of the hand-overs' slots are compared once: the first is empty wherever they were equal.
        HashSet<int> resultSlots = [.. _handedOverClosureResultSlots.Where(entry => ReferenceEquals(entry.Key.Body, _inst)).Select(entry => entry.Value)];
        HashSet<int> compared = [];
        Dictionary<int, HashSet<int>>? madeFrom = resultSlots.Count > 0
            ? ClosureResultsMadeFromEachOther([.. handed.Where(owned => Prune(owned.Type) is TypeRef.TFun).Select(owned => owned.Slot)])
            : null;
        foreach (GeneralRcOwnedSlot shared in handed.Where(owned => resultSlots.Contains(owned.Slot) && Prune(owned.Type) is TypeRef.TFun))
        {
            if (IsPlainSlotBehindArenaResult(shared))
            {
                compared.Add(shared.Slot);
            }

            foreach (GeneralRcOwnedSlot other in handed.Where(owned => !compared.Contains(owned.Slot) && owned.Slot != shared.Slot && Prune(owned.Type) is TypeRef.TFun && IsPlainSlotBehindArenaResult(owned)))
            {
                if (!AreMadeFromEachOther(madeFrom, shared.Slot, other.Slot))
                {
                    continue;
                }

                string distinctLabel = NewLabel("closure_result_slots_distinct");
                int sharedTemp = NewTemp();
                Emit(new IrInst.LoadLocal(sharedTemp, shared.Slot));
                int otherTemp = NewTemp();
                Emit(new IrInst.LoadLocal(otherTemp, other.Slot));
                int sameTemp = NewTemp();
                Emit(new IrInst.CmpIntEq(sameTemp, sharedTemp, otherTemp));
                Emit(new IrInst.JumpIfFalse(sameTemp, distinctLabel));
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                Emit(new IrInst.StoreLocal(shared.Slot, zeroTemp));
                Emit(new IrInst.Label(distinctLabel));
            }
        }
    }

    // The slots KeepLetOwnersBehindUncopiedResult made, by the body they belong to.
    private readonly HashSet<(List<IrInst> Body, int Slot)> _letOwnerSlotsBehindResult = [];

    // Such a slot is handed over whatever its owner's type: a list, a tuple, a string.
    private bool IsLetOwnerBehindUncopiedResult(GeneralRcOwnedSlot owned)
        => _letOwnerSlotsBehindResult.Contains((_inst, owned.Slot)) && IsPlainSlotBehindArenaResult(owned);

    // A counted closure an arena holder takes (a cell consed onto a loop's accumulator, a tuple)
    // whose label has no arena copy, or whose copy was declined because it captures a long list it
    // shares with another value (Lowering.UniqueCaptureIndependentCopy.cs): the holder stores the
    // counted closure as it is, and an arena holder releases nothing. Its reference goes onto a
    // list beside the function, released at the return unless the result reaches the value the
    // holder stores (`storedTemp`), and handed to the caller with a result that does. The slot
    // `parkedSlot`, unless -1, names the closure for the release behind a back edge's copy
    // (Lowering.ParkedClosureInSuccessorCell.cs).
    private void KeepUncopiedClosureBehindArenaHolder(int closureTemp, TypeRef.TFun function, int storedTemp, string uncopiedLabel, string doneLabel, int parkedSlot)
    {
        if (!UnifiedKeptOwnersEnabled)
        {
            return;
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(uncopiedLabel));
        TakeClosureFromHandedOverResultSlot(closureTemp);
        if (parkedSlot >= 0)
        {
            Emit(new IrInst.StoreLocal(parkedSlot, closureTemp));
        }

        KeepOwnerBehindArenaValue(closureTemp, function, storedTemp);
        _ = _closureListsBehindHolder.Add((_inst, _generalRcOwnedSlots[^1].Slot));
    }

    private readonly HashSet<(List<IrInst> Body, int Slot)> _closureListsBehindHolder = [];

    // Such a list was left out of what stands behind a user type of a closure beside counted fields
    // (`loop(i - 1)(Bx(wrapOf(i))([f(Unit)]))`, the loop returning its arena state), since a slot may
    // hold the returned value itself. This one holds nothing but references to closures that it took
    // over, so it goes to the caller that asks (GRC_NO_CLOSURELISTBEHINDMIXEDHOLDER).
    private bool IsClosureListBehindHolder(GeneralRcOwnedSlot owned)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURELISTBEHINDMIXEDHOLDER") is null
            && _closureListsBehindHolder.Contains((_inst, owned.Slot));

    // The owned slot a call's closure result was kept in when the callee handed it over whole
    // (KeepHandedOverClosureResult), by the body and the result's temp. A rule that releases such a
    // closure itself, or gives its reference another owner, reads the slot here and empties it: the
    // reference has one owner, whichever rule emitted first.
    private readonly Dictionary<(List<IrInst> Body, int Temp), int> _handedOverClosureResultSlots = [];

    private void NoteHandedOverClosureResultSlotOf(int resultTemp, int ownedSlot)
        => _handedOverClosureResultSlots[(_inst, resultTemp)] = ownedSlot;

    // A let that became the counted owner of the closure its call returned releases it at the end
    // of its scope (a loop's let at the back edge), and the slot the hand-over kept it in released
    // it again: the let takes it from the slot.
    private void TakeLetOwnedClosureFromHandedOverResultSlot(Frontend.Expr.Let let, int letSlot, int valueTemp)
    {
        if (LookupOwnedValue(let.Name) is { RuntimeManaged: true, IsResource: false } owner
            && owner.Slot == letSlot)
        {
            TakeClosureFromHandedOverResultSlot(valueTemp);
        }
    }

    // Emitted where the closure is known to be counted: the slot holds this closure or nothing
    // (GRC_NO_HANDEDOVERCLOSURESLOTTAKEN).
    private void TakeClosureFromHandedOverResultSlot(int closureTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_HANDEDOVERCLOSURESLOTTAKEN") is not null
            || !_handedOverClosureResultSlots.TryGetValue((_inst, closureTemp), out int ownedSlot))
        {
            return;
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
    }

    // The shared path of an arena copy a loop makes of a value it accumulates
    // (Lowering.SoleOwnerCopy.cs): the value shares cells with another, so the accumulator's arena
    // cell keeps pointing at it and its reference needs an owner that lives as long as the
    // accumulator. It goes onto a list beside the loop, one cell per iteration, released at the
    // function's return unless the result reaches the value, and handed to the caller with a
    // result that does. Before this the reference was left to nobody.
    private void KeepSharedValueBehindAccumulator(int valueTemp, TypeRef type, string sharedLabel, string doneLabel)
    {
        if (!UnifiedKeptOwnersEnabled)
        {
            return;
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(sharedLabel));
        KeepOwnerBehindArenaValue(valueTemp, Prune(type), valueTemp);
    }
}
