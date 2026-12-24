using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool NonRegularLoopRetainedHeadEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NONREGULARLOOPRETAINEDHEAD") is null;

    // A loop that handles a value of a non-regular type keeps its accumulators in the arena, and
    // an arena cell releases nothing: a reference its head takes would never be given back. That is
    // the reference to a named list (`let more = labelsOf(v) in loop(rest)(more :: groups)`), the
    // one a constructor or a tuple built in the arena takes in a field (`Waiting(more) :: marks`),
    // and a reference-counted tuple built for the cell (`(v, more) :: pairs`). The cell stays as it
    // is and the reference is kept beside it until the function returns: released there unless the
    // function's result reaches the head, in which case it is handed to the caller. A value of
    // the general contract is kept by the owner of the call result it came from.
    private LoweredValue KeepRetainedHeadOfNonRegularLoopCell(Expr.Cons cons, LoweredValue head, LoweredValueRequest request, bool lateDuplicate)
    {
        if (!NonRegularLoopRetainedHeadEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || lateDuplicate
            || _tcoCtx is not { } tco
            || !FunctionHandlesNonRegularValue(tco)
            || IsBackEdgeCopiedCell(cons)
            || (request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
                && IsRuntimeManageableListElement(head.Type, head.Temp)))
        {
            return head;
        }

        KeepReferenceHeldByArenaValue(head.Temp, Prune(head.Type));
        return head;
    }

    // Whether the value being lowered goes into a successor of such a loop that accumulates onto the
    // parameter it replaces: an owned slot of the loop holds one iteration's reference and loses
    // the earlier ones to the accumulator.
    private bool LowersNonRegularLoopAccumulator()
        => NonRegularLoopRetainedHeadEnabled
            && _tcoCtx is { } tco
            && FunctionHandlesNonRegularValue(tco)
            && LowersLoopAccumulator();

    // The same of any loop, whatever it handles.
    private bool LowersLoopAccumulator()
        => GeneralRcEnabled
            && !_inCoroutineBody
            && _loweringTcoBackEdgeArguments
            && _tcoCtx is { } tco
            && _tcoArgumentExpression is { } argument
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, tco)
            && AccumulatesOntoOwnParameter(
                NamedThroughLoopLets(FreeVars(argument, new HashSet<string>(StringComparer.Ordinal)), tco),
                tco,
                tco.ParamSlots.IndexOf(destination.Slot));

    // A reference such a successor took through an owner of its own (the tail of a cell built over
    // a named list, the owner a let-bound alias borrows) is kept with every earlier one.
    private bool KeepsReferenceOfNonRegularLoopAccumulator(int retainedTemp, TypeRef type, int reachedTemp)
    {
        if (!LowersNonRegularLoopAccumulator() || ReachesNonRegularType(type))
        {
            return false;
        }

        KeepOwnerBehindArenaValue(retainedTemp, type, reachedTemp);
        NoteFreshHeadOwnedBySlot(retainedTemp);
        return true;
    }

    // A reference-counted value built as the head of such a cell (`loop(rest)((v, more) :: pairs)`)
    // is kept the same way.
    private bool KeepsFreshHeadOfNonRegularLoopAccumulator(LoweredValue head)
    {
        TypeRef type = Prune(head.Type);
        if (!LowersNonRegularLoopAccumulator()
            || !IsNewlyProducedRcTemp(head.Temp)
            || CollectsCallArgumentRetain(head.Temp)
            || CopiesFreshScalarListHeadIntoLoopCell(head)
            || ContainsUnresolvedLayoutType(type, [])
            || ReachesNonRegularType(type)
            || !(IsGeneralRcValueType(type) || type is TypeRef.TTuple || IsCopiedOutFreshHeadType(type)))
        {
            return false;
        }

        KeepOwnerBehindArenaValue(head.Temp, type, head.Temp);
        NoteFreshHeadOwnedBySlot(head.Temp);
        return true;
    }

    // Follows a value built in the arena to the references it took and keeps each one no other
    // owner holds. A string is kept only as an element of a list literal (`[name(v)] :: groups`):
    // the strings of tuples and constructors have owners of their own.
    private void KeepReferenceHeldByArenaValue(int temp, TypeRef type, bool inLiteral = false)
    {
        if (!_loweringTcoBackEdgeArguments && CollectsCallArgumentRetain(temp))
        {
            // The call the cell is an argument of releases it.
            return;
        }

        if (type is not (TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TStr)
            || IsFreshHeadOwnedBySlot(temp)
            || StoredIntoOwnedSlot(temp)
            || ContainsUnresolvedLayoutType(type, [])
            || ReachesNonRegularType(type))
        {
            return;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.RcDup { RuntimeManaged: true } when type is TypeRef.TStr ? inLiteral : type is TypeRef.TList && !IsGeneralRcValueType(type):
            case IrInst.Alloc { RuntimeManaged: true } when type is TypeRef.TTuple && !IsGeneralRcValueType(type):
                ForgetCallArgumentArenaRetain(temp);
                KeepOwnerBehindArenaValue(temp, type, temp);
                NoteFreshHeadOwnedBySlot(temp);
                break;
            case not null when type is TypeRef.TStr && inLiteral && IsNewlyProducedRcTemp(temp):
                KeepOwnerBehindArenaValue(temp, type, temp);
                NoteFreshHeadOwnedBySlot(temp);
                break;
            case IrInst.Alloc { RuntimeManaged: false } when type is TypeRef.TList literal:
                KeepReferencesInArenaFields(temp, [literal.Element, literal], inLiteral: true);
                break;
            case IrInst.Alloc { RuntimeManaged: false } when type is TypeRef.TTuple tuple:
                KeepReferencesInArenaFields(temp, tuple.Elements);
                break;
            case IrInst.AllocAdt { RuntimeManaged: false, FieldCount: > 0 } allocation when type is TypeRef.TNamedType named:
                if (named.Symbol.Constructors.FirstOrDefault(constructor => GetConstructorTag(constructor) == allocation.Tag) is { } built
                    && built.Arity == allocation.FieldCount)
                {
                    KeepReferencesInArenaFields(temp, [.. Enumerable.Range(0, built.Arity).Select(index => InstantiateConstructorParameterType(built, index, named))]);
                }

                break;
        }
    }

    private void KeepReferencesInArenaFields(int cellTemp, IReadOnlyList<TypeRef> fieldTypes, bool inLiteral = false)
    {
        foreach ((int source, int index) in FieldsStoredInto(cellTemp).Where(field => field.Index < fieldTypes.Count))
        {
            KeepReferenceHeldByArenaValue(source, Prune(fieldTypes[index]), inLiteral);
        }
    }

    // What each field of a cell built in this function was stored from.
    private List<(int Source, int Index)> FieldsStoredInto(int cellTemp)
    {
        List<(int Source, int Index)> fields = [];
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.SetAdtField field when field.Ptr == cellTemp:
                    fields.Add((field.Source, field.FieldIndex));
                    break;
                case IrInst.StoreMemOffset store when store.BasePtr == cellTemp:
                    fields.Add((store.Source, store.OffsetBytes / 8));
                    break;
            }
        }

        return fields;
    }

    // Pushes an owner onto a list of its own that an owned slot keeps until this function returns,
    // released there unless the function's result reaches `reachedTemp`, a value that points into
    // the owner. The slot's list grows by one cell each time the instruction runs.
    private void KeepOwnerBehindArenaValue(int ownerTemp, TypeRef ownerType, int reachedTemp)
    {
        string doneLabel = NewLabel("owner_behind_arena_value_none");
        EmitSkipUnlessReferenceCounted(ownerTemp, doneLabel);
        int keptSlot = NewLocal();
        int previousTemp = NewTemp();
        Emit(new IrInst.LoadLocal(previousTemp, keptSlot));
        int keptTemp = NewTemp();
        Emit(new IrInst.Alloc(keptTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(keptTemp, 0, ownerTemp));
        Emit(new IrInst.StoreMemOffset(keptTemp, 8, previousTemp));
        Emit(new IrInst.StoreLocal(keptSlot, keptTemp));
        Emit(new IrInst.Label(doneLabel));
        NoteRoundParkList(keptSlot, ownerType);
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            keptSlot,
            new TypeRef.TList(ownerType),
            Loop: null,
            Branches: [],
            HandedOwnersOf: reachedTemp));
    }

    // A list of owners kept behind an arena value, whatever the owners' type.
    private static bool IsOwnerListBehindArenaValue(GeneralRcOwnedSlot owned)
        => owned is { HandedOwnersOf: >= 0, Type: TypeRef.TList } or { KeptOf: >= 0, Type: TypeRef.TList }
            || IsReceivedOwnerLists(owned);
}
