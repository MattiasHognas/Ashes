using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A pattern-bound part of a loop parameter stored in an arena aggregate the loop returns: a tuple
/// (`| (s, o, b) :: rest -> if s == slot then (o, b) else loop(rest)`), a cell (`b :: []`) or a
/// literal's cell (`[b]`). The exit releases the parameter whole once it is placed on the
/// reference-counted heap. The tuple and the cell took the pattern owner's duplicate of the part,
/// which became a retain: an arena aggregate releases nothing and the caller takes an arena result
/// as one with no references of its own, so every call left the part behind. The literal's cell
/// took no duplicate at all, and the exit freed the part the result still held.
///
/// The aggregate takes an arena copy of the part instead, as it does of a loop parameter it returns
/// (<see cref="DeferArenaCopyOfPendingLoopResultParameter"/>): the copy lives in the arena the
/// result is returned in. A part whose root parameter stays in the arena keeps the unplaced marker,
/// a borrow of a value the exit does not release. A duplicate another rule uses beyond the store
/// into the aggregate (a slot a join's copy fills, a release behind a normalization) is left to that
/// rule.
/// </summary>
public sealed partial class Lowering
{
    private static bool LoopResultPatternPartCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTPATTERNPART") is null;

    // Whether an aggregate built here is part of the loop's result and nothing but its exit.
    private bool BuildsLoopResultAggregate(bool tailPosition)
        => LoopResultPatternPartCopyEnabled
            && GeneralRcEnabled
            && tailPosition
            && _tcoCtx is not null
            && _backEdgeArgumentPosition is null
            && _tcoArgumentDestination is null
            && _callArgumentRetainFrame is null
            && _constructorFieldArgument is null;

    private static bool LoopResultConstructorFieldCellEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTCONSTRUCTORFIELDCELL") is null;

    // The argument of an arena constructor the loop returns as its result (`Many(h :: t)`): a cell
    // built as that argument is part of the loop's result as the constructor is.
    private Expr? _loopResultConstructorField;

    private Expr? EnterLoopResultConstructorField(Expr argument, bool declined)
    {
        Expr? saved = _loopResultConstructorField;
        _loopResultConstructorField = !declined
            && LoopResultConstructorFieldCellEnabled
            && _tcoCtx is { InTailPosition: true }
            && BuildsLoopResultAggregate(tailPosition: true)
                ? argument
                : null;
        return saved;
    }

    private bool IsLoopResultConstructorFieldCell(Expr.Cons cons)
        => _loopResultConstructorField is { } field && ReferenceEquals(StripOrSelf(field), cons);

    // A list literal the loop returns, by itself or as the argument of the arena constructor it
    // returns (`if i <= 0 then Some([a]) else ..`): the retain its cell took of a parameter or a
    // binding is left behind the result's copy in both (GRC_NO_LOOPRESULTCONSTRUCTORFIELDLITERAL).
    private bool IsLoopResultLiteral(Expr.ListLit list, bool tailPosition)
        => tailPosition && _constructorFieldArgument is null
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTCONSTRUCTORFIELDLITERAL") is null
                && _loopResultConstructorField is { } field
                && ReferenceEquals(StripOrSelf(field), list);

    private static bool LoopResultLiteralTupleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTLITERALTUPLE") is null;

    // A tuple written as an element of a list literal the loop returns (`else [(name, name)]`) is
    // part of the loop's result as the literal's arena cell is, though the literal lowers its
    // elements out of tail position: the duplicates it took of pattern owners wait for placement
    // and become arena copies like a tail-position tuple's. Left as retains, the arena tuple
    // released nothing and every call left the part behind.
    private Expr? _loopResultLiteralElement;

    private LoweredValue LowerLoopResultLiteralElement(Expr.ListLit list, int index, bool tailPosition, LoweredValueRequest request, Func<LoweredValue> lower)
    {
        Expr? saved = _loopResultLiteralElement;
        _loopResultLiteralElement = LoopResultLiteralTupleEnabled
            && StripOrSelf(list.Elements[index]) is Expr.TupleLit
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            && !IsBackEdgeCopiedCell(list)
            && BuildsLoopResultAggregate(tailPosition)
                ? list.Elements[index]
                : null;
        try
        {
            return lower();
        }
        finally
        {
            _loopResultLiteralElement = saved;
        }
    }

    private bool IsLoopResultLiteralElementTuple(Expr.TupleLit tuple)
        => _loopResultLiteralElement is { } element && ReferenceEquals(StripOrSelf(element), tuple);

    private void DeferArenaCopiesOfLoopResultTupleParts(
        Expr.TupleLit tuple,
        List<LoweredValue> elements,
        List<(int Temp, TypeRef Type)> duplicates,
        (bool RuntimeManaged, bool TailPosition, bool CopiedSuccessor) placement)
    {
        DeferArenaCopiesOfLoopResultTuplePatternParts(duplicates, placement.RuntimeManaged, placement.TailPosition, placement.CopiedSuccessor);
        DeferArenaCopiesOfLoopResultTupleParameters(tuple, elements, placement.RuntimeManaged, placement.TailPosition, placement.CopiedSuccessor);
    }

    private static bool LoopResultTupleParameterCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTTUPLEPARAMETER") is null;

    // A loop parameter stored whole in an arena tuple the loop returns (`then (t, temps)`) took a
    // retain the tuple never releases, while the exit releases the parameter once it is placed on
    // the reference-counted heap. The retain becomes an arena copy at finalization, as for a cell.
    private void DeferArenaCopiesOfLoopResultTupleParameters(
        Expr.TupleLit tuple,
        List<LoweredValue> elements,
        bool runtimeManaged,
        bool tailPosition,
        bool copiedSuccessor)
    {
        if (runtimeManaged
            || copiedSuccessor
            || !LoopResultTupleParameterCopyEnabled
            || !BuildsLoopResultAggregate(tailPosition)
            || _tcoCtx is not { } tco)
        {
            return;
        }

        for (int i = 0; i < elements.Count; i++)
        {
            int temp = elements[i].Temp;
            if (DefinitionOf(temp) is IrInst.RcDup duplicate
                && TryResolveTcoParameterRead(tuple.Elements[i], elements[i].Type, out bool isFieldRead) is not null
                && !isFieldRead
                && !_pendingArenaParameterCopies.Exists(pending => pending.DupTemp == temp))
            {
                _pendingArenaParameterCopies.Add(new PendingArenaParameterCopy(tco, temp, duplicate.SourceTemp, elements[i].Type, NeedsCompleteCopy: true));
            }
        }
    }

    // Whether EmitDeepCopy copies a value of the type completely. Where it falls back to the value
    // itself (a list of tuples holding an ADT with a list field, a resource), the "copy" is the
    // parameter without the retain, and the tuple slot's owned release and the exit's release of the
    // parameter release it twice: the retain stays.
    private bool DeepCopyIsComplete(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        return pruned switch
        {
            TypeRef.TStr or TypeRef.TBytes => true,
            TypeRef.TTuple tuple => tuple.Elements.All(DeepCopyIsComplete),
            TypeRef.TList list => ListDeepCopyIsComplete(Prune(list.Element)),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name) && IsDeepCopyOutSafeType(named),
            _ => CanArenaReset(pruned),
        };
    }

    // The branches of EmitListDeepCopy that copy rather than share.
    private bool ListDeepCopyIsComplete(TypeRef element)
        => CanArenaReset(element)
            || element is TypeRef.TStr
            || (element is TypeRef.TList inner && CanArenaReset(Prune(inner.Element)))
            || IsDeepCopyOutSafeType(element);

    // The duplicates an arena tuple in the loop's tail position took of pattern owners wait for the
    // owners' placement; each becomes an arena copy if it turns into a retain.
    private void DeferArenaCopiesOfLoopResultTuplePatternParts(
        List<(int Temp, TypeRef Type)> duplicates,
        bool runtimeManaged,
        bool tailPosition,
        bool copiedSuccessor)
    {
        if (runtimeManaged || copiedSuccessor || !BuildsLoopResultAggregate(tailPosition))
        {
            return;
        }

        foreach ((int temp, TypeRef type) in duplicates)
        {
            DeferArenaCopyOfPatternPartDuplicate(temp, type);
        }
    }

    // The same for an arena cell in the loop's tail position or built as an argument of an arena
    // constructor there: its head's and its tail's duplicates.
    private void DeferArenaCopiesOfLoopResultCellPatternParts(
        Expr.Cons cons,
        int cellTemp,
        bool tailPosition,
        (int Temp, TypeRef Type) head,
        (int Temp, TypeRef Type) tail)
    {
        if (IsBackEdgeCopiedCell(cons)
            || DefinitionOf(cellTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || !(BuildsLoopResultAggregate(tailPosition) || IsLoopResultConstructorFieldCell(cons)))
        {
            return;
        }

        DeferArenaCopyOfPatternPartDuplicate(head.Temp, head.Type);
        DeferArenaCopyOfPatternPartDuplicate(tail.Temp, tail.Type);
    }

    // A literal's element bound out of a pattern takes the owner's duplicate when its cell is an
    // arena cell of the loop's result, deferred like a cell's. Answers the head the cell stores.
    private int DuplicateLoopResultLiteralPatternPart(Expr.ListLit list, Expr element, int headTemp, bool tailPosition, LoweredValueRequest request)
    {
        if (request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || IsBackEdgeCopiedCell(list)
            || !BuildsLoopResultAggregate(tailPosition))
        {
            return headTemp;
        }

        return DuplicatePerceusPatternOwnerForAggregate(element, headTemp);
    }

    // The literal's cell: an arena cell defers the duplicate, a reference-counted one borrows the
    // head as before.
    private void SettleLoopResultLiteralPatternPart(int headTemp, int duplicateTemp, int cellTemp, TypeRef type)
    {
        if (duplicateTemp == headTemp)
        {
            return;
        }

        if (DefinitionOf(cellTemp) is IrInst.Alloc { RuntimeManaged: false })
        {
            DeferArenaCopyOfPatternPartDuplicate(duplicateTemp, type);
            return;
        }

        int index = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == duplicateTemp);
        if (index >= 0 && _inst[index] is IrInst.RcDup { RuntimeManaged: false } marker)
        {
            _inst[index] = new IrInst.Borrow(marker.Target, marker.SourceTemp) { Location = marker.Location };
            PatternOwnerAggregateDuplicates.Remove(duplicateTemp);
        }
    }

    private void DeferArenaCopyOfPatternPartDuplicate(int temp, TypeRef type)
    {
        if (temp < 0 || _tcoCtx is not { } tco)
        {
            return;
        }

        int index = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == temp);
        if (index >= 0 && _inst[index] is IrInst.RcDup { RuntimeManaged: false } marker)
        {
            _pendingArenaParameterCopies.Add(new PendingArenaParameterCopy(tco, temp, marker.SourceTemp, type, PatternPart: true));
        }
    }

    // A duplicate another rule uses beyond the store into its aggregate stays a retain.
    private bool IsPatternPartDuplicateUsedElsewhere(PendingArenaParameterCopy pending)
        => pending.PatternPart
            && _inst.Exists(instruction => !(instruction is IrInst.StoreMemOffset store && store.Source == pending.DupTemp)
                && StateMachineTransform.GetUsedTemps(instruction).Contains(pending.DupTemp));
}
