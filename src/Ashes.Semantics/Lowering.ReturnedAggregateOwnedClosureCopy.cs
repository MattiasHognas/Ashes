namespace Ashes.Semantics;

// The copy a function returns in place of an arena result reaching its owned closures
// (Lowering.ReturnedTupleOwnedClosurePartCopy.cs), for any finite shape: tuples and constructors
// nested in one another, and lists of closures (`let p = [pairUp, pairUp] in same(p)`,
// `Some(same(p))`, `same((pairUp, pairUp))`). Every cell is rebuilt in the arena, every string is
// copied, and every counted closure is replaced by its arena copy, whichever owned slot it came from,
// so the copy holds nothing of any owned closure and all their slots are released behind it, two
// slots holding one closure too: each owns a reference of its own. A list is copied only while it is
// no longer than the function has owned closures, so a function building a list cell by cell copies
// no spine per call. A part on the counted heap other than a string, a longer list, or a closure its
// dispatcher declines returns the result as it was and keeps the slots
// (GRC_NO_RETURNEDAGGREGATEOWNEDCLOSURECOPY leaves only the tuple around one closure).
public sealed partial class Lowering
{
    private static bool ReturnedAggregateOwnedClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDAGGREGATEOWNEDCLOSURECOPY") is null;

    private const int MaxReturnedAggregateDepth = 4;

    private const int MaxReturnedAggregateOwnedClosures = 8;

    // The temp to return: the result, or its copy when it was an arena value with an arena copy.
    private int CopyOwnedClosurePartOfReturnedTuple(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        TypeRef result = Prune(resultType);
        List<KeptOwnerAwaitingResultCopy> owners = TakeOwnersBehindIndependentCopy(inLoop);
        if (!ReturnedTupleOwnedClosurePartCopyEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || inLoop
            || _inCoroutineBody
            || IsRuntimeManagedResultTemp(resultTemp))
        {
            return resultTemp;
        }

        List<GeneralRcOwnedSlot> slots = CopiesReturnedAggregate(result, resultTemp) ? [.. kept.Where(HasArenaCopyOfOwnedClosureSlot)] : [];
        List<GeneralRcOwnedSlot> applied = AppliedOwnedClosureSlots(slots);
        List<GeneralRcOwnedSlot> plain = applied.Count == 0 ? slots : [.. slots.Except(applied)];
        bool copiesClosures = plain.Count > 0 && slots.Count <= MaxReturnedAggregateOwnedClosures;
        List<GeneralRcOwnedSlot> values = ValuesBehindIndependentCopy(kept, owners.Count);
        int independentOnly = owners.Count + values.Count + (IndependentResultCopyEnabled ? applied.Count : 0);
        bool copiesAll = independentOnly is > 0 and <= MaxReturnedAggregateOwnedClosures && HoldsClosurePart(result, 0) && HasReturnedAggregateCopy(result, 0);
        if (!copiesClosures && !copiesAll)
        {
            KeepLetOwnersBehindUncopiedResult(owners, result);
            return resultTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string doneLabel = NewLabel("returned_aggregate_closures_kept");
        if (copiesAll)
        {
            string declinedLabel = NewLabel("independent_result_copy_declined");
            EmitSkipUnlessAnyKeptValue([.. owners.Select(entry => entry.Owner.Slot), .. values.Select(owned => owned.Slot), .. applied.Select(owned => owned.Slot)], declinedLabel);
            List<GeneralRcOwnedSlot> closures = result is TypeRef.TFun ? ClosureSlotsBehindIndependentClosureCopy(kept) : slots;
            EmitIndependentResultCopy(resultTemp, result, resultSlot, closures.Count is > 0 and <= MaxReturnedAggregateOwnedClosures ? [.. closures, .. values] : values, owners, declinedLabel);
            ReleaseRetainedClosureFieldsOfCopiedTuple(resultTemp, result);
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(declinedLabel));
            ReleaseValuesBehindEvidenceClosure(resultTemp, result, resultSlot, (values, owners), doneLabel);
            ReleaseValuesBehindHandedOverClosure(resultTemp, result, values, owners);
            // What a counted closure did not take over is handed on.
            KeepLetOwnersBehindUncopiedResult(owners, result);
        }

        if (copiesClosures)
        {
            EmitSkipUnlessAnyOwnedClosure(plain, doneLabel);
            Emit(new IrInst.StoreLocal(resultSlot, EmitReturnedResultCopy(resultTemp, result, slots.Count, doneLabel)));
            EmitGeneralRcOwnedSlotDrops([.. plain, .. CopiedStringSlots(kept)]);
        }

        Emit(new IrInst.Label(doneLabel));
        int returnedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(returnedTemp, resultSlot));
        return returnedTemp;
    }

    // A closure result's independent copy (`let g = single(src) in let h = wrap(g)("w") in h`, made
    // for the owned list) holds an arena copy of every closure it captured, so the owned closures
    // are released behind it as they are behind an aggregate's; kept, they were never released,
    // since the copy's captured closure is no counted one a later counted copy could own
    // (GRC_NO_CLOSURESBEHINDINDEPENDENTCLOSURECOPY).
    private List<GeneralRcOwnedSlot> ClosureSlotsBehindIndependentClosureCopy(List<GeneralRcOwnedSlot> kept)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURESBEHINDINDEPENDENTCLOSURECOPY") is null
            ? [.. kept.Where(HasArenaCopyOfOwnedClosureSlot)]
            : [];

    private bool CopiesReturnedAggregate(TypeRef result, int resultTemp)
        => ReturnedAggregateOwnedClosureCopyEnabled
            ? result is not TypeRef.TFun && HoldsClosurePart(result, 0) && HasReturnedAggregateCopy(result, 0)
            : result is TypeRef.TTuple tuple && SoleClosurePart(tuple) >= 0 && ArenaLiteralTemp(resultTemp, 0) is null;

    private bool HoldsClosurePart(TypeRef type, int depth)
        => depth == 0
            ? RememberedTypeAnswer(TypeQuestion.HoldsClosurePart, type, static (lowering, asked) =>
                lowering.HoldsClosurePart(asked, 0, new Dictionary<string, int>(StringComparer.Ordinal)))
            : HoldsClosurePart(type, depth, new Dictionary<string, int>(StringComparer.Ordinal));

    // A type without a closure is walked to the full depth along every field. A syntax tree's
    // expression type names itself in dozens of fields, so each named type is walked once per
    // shallower depth it is met at, not once per path to it.
    private bool HoldsClosurePart(TypeRef type, int depth, Dictionary<string, int> walkedFrom)
        => depth <= MaxReturnedAggregateDepth && Prune(type) switch
        {
            TypeRef.TFun => true,
            TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsClosurePart(element, depth + 1, walkedFrom)),
            TypeRef.TList list => HoldsClosurePart(list.Element, depth + 1, walkedFrom),
            TypeRef.TNamedType named => IsWalkedFromShallower(named, depth, walkedFrom)
                && ConstructorFieldTypes(named).Any(field => HoldsClosurePart(field, depth + 1, walkedFrom)),
            _ => false,
        };

    // Whether the type is met at a shallower depth than before, which reaches further than the
    // earlier walk did; a walk from the same depth or deeper has the earlier one's answer.
    private bool IsWalkedFromShallower(TypeRef.TNamedType named, int depth, Dictionary<string, int> walkedFrom)
    {
        string key = Pretty(named);
        if (walkedFrom.TryGetValue(key, out int earlier) && earlier <= depth)
        {
            return false;
        }

        walkedFrom[key] = depth;
        return true;
    }

    // A shape of scalars, strings, closures and finite aggregates of them.
    private bool HasReturnedAggregateCopy(TypeRef type, int depth)
        => depth <= MaxReturnedAggregateDepth && Prune(type) switch
        {
            { } part when _copiesCountedCells && IsPlainPartWithArenaCopy(part) => true,
            TypeRef.TFun or TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune => true,
            TypeRef.TTuple tuple => tuple.Elements.All(element => HasReturnedAggregateCopy(element, depth + 1)),
            TypeRef.TList list => HoldsClosurePart(list, depth) && HasReturnedAggregateCopy(list.Element, depth + 1),
            TypeRef.TNamedType named => !named.Symbol.IsZeroCost
                && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && (ConstructorFieldTypes(named).All(field => HasReturnedAggregateCopy(field, depth + 1))
                    || HasCopyBesideOpenConstructors(named, depth)),
            _ => false,
        };

    // A type parameter nothing has settled where the function returns: the error of a function that
    // builds `Ok` cells only (`Ok((b, f))`), whose result had no copy at all while `Some((b, f))` had
    // one. The constructors without such a field are copied, and a value built by one with it, whose
    // layout is unknown, is returned as it was (GRC_NO_COPYBESIDEOPENCONSTRUCTOR).
    private bool HasCopyBesideOpenConstructors(TypeRef.TNamedType named, int depth)
        => Environment.GetEnvironmentVariable("GRC_NO_COPYBESIDEOPENCONSTRUCTOR") is null
            && named.Symbol.Constructors.Any(constructor => constructor.Arity > 0 && !HasOpenField(constructor, named))
            && named.Symbol.Constructors.All(constructor => HasOpenField(constructor, named)
                || Enumerable.Range(0, constructor.Arity).All(index => HasReturnedAggregateCopy(InstantiateConstructorParameterType(constructor, index, named), depth + 1)));

    private bool HasOpenField(ConstructorSymbol constructor, TypeRef.TNamedType named)
        => Enumerable.Range(0, constructor.Arity).Any(index => Prune(InstantiateConstructorParameterType(constructor, index, named)) is TypeRef.TVar);

    // Nothing is copied when no slot holds a counted closure on this path.
    private void EmitSkipUnlessAnyOwnedClosure(List<GeneralRcOwnedSlot> slots, string doneLabel)
    {
        string ownedLabel = NewLabel("returned_aggregate_owned_closure");
        foreach (GeneralRcOwnedSlot owned in slots)
        {
            string nextLabel = NewLabel("returned_aggregate_no_owned_closure");
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
            EmitSkipUnlessReferenceCounted(valueTemp, nextLabel);
            Emit(new IrInst.Jump(ownedLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(ownedLabel));
    }

    private int EmitReturnedAggregateCopy(int valueTemp, TypeRef type, int listLimit, string keptLabel)
    {
        TypeRef pruned = Prune(type);
        if (_copiesCountedCells && IsPlainPartWithArenaCopy(pruned))
        {
            return EmitSharesNothingArenaCopy(valueTemp, pruned);
        }

        switch (pruned)
        {
            case TypeRef.TStr:
                return EmitDeepCopy(valueTemp, pruned, IrInst.CopyOutPurpose.ArenaResultBoundary);
            case TypeRef.TFun function:
                return EmitReturnedClosureCopy(valueTemp, function, keptLabel);
            case TypeRef.TTuple tuple:
                EmitJumpIfReferenceCounted(valueTemp, keptLabel);
                return EmitReturnedTupleCopy(valueTemp, tuple, listLimit, keptLabel);
            case TypeRef.TList list when _copiesCountedCells:
                return EmitCountedListArenaCopy(valueTemp, Prune(list.Element), keptLabel);
            case TypeRef.TList list:
                return EmitReturnedListCopy(valueTemp, Prune(list.Element), listLimit, keptLabel);
            case TypeRef.TNamedType named:
                return EmitReturnedConstructorCopy(valueTemp, named, listLimit, keptLabel);
            default:
                return valueTemp;
        }
    }

    // While set, a counted cell met inside the returned value is read like an arena one: every part of it
    // is copied, and whoever owns the cell keeps it.
    private bool _readsCountedParts;

    // The result's copy. A tuple stored in an arena cell may be a counted one a slot of the function
    // owns (`let b = .. in Ok((b, f))`): it stopped the copy, and the slot kept it with every closure
    // in it. Only the result itself being counted still does, since its reference is the caller's
    // (GRC_NO_COPYOFCOUNTEDPARTS).
    private int EmitReturnedResultCopy(int resultTemp, TypeRef result, int listLimit, string keptLabel)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COPYOFCOUNTEDPARTS") is not null)
        {
            return EmitReturnedAggregateCopy(resultTemp, result, listLimit, keptLabel);
        }

        bool saved = _readsCountedParts;
        EmitJumpIfReferenceCounted(resultTemp, keptLabel);
        _readsCountedParts = true;
        int copyTemp = EmitReturnedAggregateCopy(resultTemp, result, listLimit, keptLabel);
        _readsCountedParts = saved;
        // Lifetime placement releases here what the arena cells of the function retained.
        Emit(new IrInst.Label(NewLabel(ReturnedResultCopiedLabel)));
        return copyTemp;
    }

    // Starts the label reached once a returned result has been replaced by a copy sharing nothing.
    internal const string ReturnedResultCopiedLabel = "returned_result_copied";

    private void EmitJumpIfReferenceCounted(int valueTemp, string label)
    {
        if (_copiesCountedCells || _readsCountedParts)
        {
            return;
        }

        string arenaLabel = NewLabel("returned_aggregate_in_arena");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(label));
        Emit(new IrInst.Label(arenaLabel));
    }

    // An arena closure borrows no counted closure and is stored as it is.
    private int EmitReturnedClosureCopy(int closureTemp, TypeRef.TFun function, string keptLabel)
    {
        int copySlot = NewLocal();
        Emit(new IrInst.StoreLocal(copySlot, closureTemp));
        string storedLabel = NewLabel("returned_aggregate_closure_stored");
        if (!_independentReturnedCopy)
        {
            EmitSkipUnlessReferenceCounted(closureTemp, storedLabel);
        }

        if (HasFreeTypeVariables(function))
        {
            _evidenceCaptureDispatcherTypes.Add(Pretty(ResolveTypeDeep(function)));
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = NewTemp();
        string dispatcher = _independentReturnedCopy ? IndependentClosureCopyDispatcherLabel(function) : ArenaClosureCopyDispatcherLabel(function);
        int depthTemp = zeroTemp;
        if (_independentReturnedCopy)
        {
            depthTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(depthTemp, IndependentCopyDepth));
        }

        Emit(new IrInst.CallKnown(copyTemp, dispatcher, depthTemp, closureTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, keptLabel));
        Emit(new IrInst.StoreLocal(copySlot, copyTemp));
        Emit(new IrInst.Label(storedLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, copySlot));
        return storedTemp;
    }

    private int EmitReturnedTupleCopy(int tupleTemp, TypeRef.TTuple tuple, int listLimit, string keptLabel)
    {
        int[] elementTemps = new int[tuple.Elements.Count];
        for (int index = 0; index < elementTemps.Length; index++)
        {
            int elementTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(elementTemp, tupleTemp, index * 8));
            elementTemps[index] = EmitReturnedAggregateCopy(elementTemp, tuple.Elements[index], listLimit, keptLabel);
        }

        int copyTemp = NewTemp();
        Emit(new IrInst.Alloc(copyTemp, elementTemps.Length * 8));
        for (int index = 0; index < elementTemps.Length; index++)
        {
            Emit(new IrInst.StoreMemOffset(copyTemp, index * 8, elementTemps[index]));
        }

        return copyTemp;
    }

    // At most listLimit cells, each copied cell stored as its predecessor's tail.
    private int EmitReturnedListCopy(int listTemp, TypeRef elementType, int listLimit, string keptLabel)
    {
        int headSlot = NewLocal();
        int sourceSlot = NewLocal();
        int previousSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(headSlot, zeroTemp));
        Emit(new IrInst.StoreLocal(sourceSlot, listTemp));
        string doneLabel = NewLabel("returned_aggregate_list_copied");
        for (int cell = 0; cell <= listLimit; cell++)
        {
            int sourceTemp = NewTemp();
            Emit(new IrInst.LoadLocal(sourceTemp, sourceSlot));
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, sourceTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
            if (cell == listLimit)
            {
                Emit(new IrInst.Jump(keptLabel));
                break;
            }

            EmitJumpIfReferenceCounted(sourceTemp, keptLabel);
            int headTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(headTemp, sourceTemp, 0));
            int copiedHeadTemp = EmitReturnedAggregateCopy(headTemp, elementType, listLimit, keptLabel);
            int cellTemp = NewTemp();
            Emit(new IrInst.Alloc(cellTemp, 16));
            Emit(new IrInst.StoreMemOffset(cellTemp, 0, copiedHeadTemp));
            Emit(new IrInst.StoreMemOffset(cellTemp, 8, zeroTemp));
            if (cell == 0)
            {
                Emit(new IrInst.StoreLocal(headSlot, cellTemp));
            }
            else
            {
                int previousTemp = NewTemp();
                Emit(new IrInst.LoadLocal(previousTemp, previousSlot));
                Emit(new IrInst.StoreMemOffset(previousTemp, 8, cellTemp));
            }

            Emit(new IrInst.StoreLocal(previousSlot, cellTemp));
            int tailTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(tailTemp, sourceTemp, 8));
            Emit(new IrInst.StoreLocal(sourceSlot, tailTemp));
        }

        Emit(new IrInst.Label(doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, headSlot));
        return copyTemp;
    }

    private int EmitReturnedConstructorCopy(int valueTemp, TypeRef.TNamedType named, int listLimit, string keptLabel)
    {
        int copySlot = NewLocal();
        Emit(new IrInst.StoreLocal(copySlot, valueTemp));
        string doneLabel = NewLabel("returned_aggregate_constructor_copied");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        EmitJumpIfReferenceCounted(valueTemp, keptLabel);
        bool tagless = IsTaglessAdt(named);
        int tagTemp = -1;
        if (!tagless)
        {
            tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, valueTemp));
        }

        // A constructor without fields is one cell for all where it is in the arena; a counted one is
        // released with the cell holding it.
        foreach (ConstructorSymbol constructor in named.Symbol.Constructors.Where(constructor => constructor.Arity > 0 || _readsCountedParts))
        {
            string nextLabel = NewLabel("returned_aggregate_constructor_next");
            if (!tagless)
            {
                int knownTagTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(knownTagTemp, GetConstructorTag(constructor)));
                int matchesTemp = NewTemp();
                Emit(new IrInst.CmpIntEq(matchesTemp, tagTemp, knownTagTemp));
                Emit(new IrInst.JumpIfFalse(matchesTemp, nextLabel));
            }

            if (HasOpenField(constructor, named))
            {
                Emit(new IrInst.Jump(keptLabel));
            }
            else
            {
                Emit(new IrInst.StoreLocal(copySlot, EmitReturnedConstructorCellCopy(valueTemp, constructor, named, tagless, listLimit, keptLabel)));
                Emit(new IrInst.Jump(doneLabel));
            }

            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Label(doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, copySlot));
        return copyTemp;
    }

    private int EmitReturnedConstructorCellCopy(int valueTemp, ConstructorSymbol constructor, TypeRef.TNamedType named, bool tagless, int listLimit, string keptLabel)
    {
        int[] fieldTemps = new int[constructor.Arity];
        for (int index = 0; index < fieldTemps.Length; index++)
        {
            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, valueTemp, index, tagless));
            fieldTemps[index] = EmitReturnedAggregateCopy(fieldTemp, InstantiateConstructorParameterType(constructor, index, named), listLimit, keptLabel);
        }

        int cellTemp = NewTemp();
        Emit(new IrInst.AllocAdt(cellTemp, GetConstructorTag(constructor), constructor.Arity, Tagless: tagless));
        for (int index = 0; index < fieldTemps.Length; index++)
        {
            Emit(new IrInst.SetAdtField(cellTemp, index, fieldTemps[index], tagless));
        }

        return cellTemp;
    }
}
