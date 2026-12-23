namespace Ashes.Semantics;

// `match b with | Jobs(js) -> Two(text, js)` over an owned value b: the arena cell returned holds a
// part of b, not b itself, so no owned slot's value moves into the counted copy a wrapped result is
// handed over as, and every owner the function had was kept behind the result.
//
// When the cell's field is counted, or the empty list, the counted copy takes a reference of its own
// to it instead. A counted cell holds counted cells, static data and inline values only, so that one
// reference keeps everything below it; the string fields are retained or copied as for a wrapped
// value. A list of strings or inline values with a few arena cells in front of a counted rest
// (`Jobs("new" :: js)`) gets counted copies of those cells and shares the rest: at most
// MaxSharedCopyCells cells, so a call costs a constant whatever the length of the list. The copy
// then borrows nothing, and every owned value is released behind it. Any other field in the arena,
// and a constructor with a field that may hold a closure, keep the result as it was
// (GRC_NO_RESULTOFOWNEDPARTS).
public sealed partial class Lowering
{
    private void EmitResultOfOwnedPartsHandOver(
        int resultTemp,
        int resultSlot,
        TypeRef resultType,
        List<WrappedResultConstructor> wrappers,
        List<GeneralRcOwnedSlot> candidates,
        List<GeneralRcOwnedSlot> releasable,
        string doneLabel)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RESULTOFOWNEDPARTS") is not null
            || candidates.Count == 0
            || Prune(resultType) is not TypeRef.TNamedType named)
        {
            return;
        }

        foreach (WrappedResultConstructor wrapper in wrappers.Where(wrapper => HoldsNoHiddenReference(named, wrapper)))
        {
            ConstructorSymbol constructor = WrappedConstructorSymbol(named, wrapper);
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, wrapper.ContractField, named));
            bool copiesPrefix = fieldType is TypeRef.TList list && (Prune(list.Element) is TypeRef.TStr || CanArenaReset(Prune(list.Element)));
            string otherLabel = NewLabel("result_of_owned_parts_other");
            EmitSkipUnlessWrappedConstructor(resultTemp, [wrapper], otherLabel);
            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, resultTemp, wrapper.ContractField, wrapper.Tagless));
            if (copiesPrefix)
            {
                EmitSkipUnlessShortArenaPrefix(fieldTemp, otherLabel);
            }
            else
            {
                EmitSkipUnlessCountedOrEmpty(fieldTemp, otherLabel);
            }

            EmitWrappedResultCopy(resultTemp, resultSlot, wrapper,
                copiesPrefix ? valueTemp => EmitRuntimeManagedTcoParamCopy(valueTemp, fieldType) : EmitRuntimeManagedNullableDup);
            EmitResultHandOverMask(WholeResultHandedOverBit);
            EmitGeneralRcOwnedSlotDrops(releasable);
            EmitGeneralRcOwnedSlotDrops(candidates);
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(otherLabel));
        }
    }

    private ConstructorSymbol WrappedConstructorSymbol(TypeRef.TNamedType named, WrappedResultConstructor wrapper)
        => named.Symbol.Constructors.First(candidate => GetConstructorTag(candidate) == wrapper.Tag);

    private bool HoldsNoHiddenReference(TypeRef.TNamedType named, WrappedResultConstructor wrapper)
    {
        ConstructorSymbol constructor = WrappedConstructorSymbol(named, wrapper);
        return !wrapper.Tagless
            && Enumerable.Range(0, constructor.Arity).All(index =>
                !MayHoldHiddenReference(InstantiateConstructorParameterType(constructor, index, named), new HashSet<string>(StringComparer.Ordinal)));
    }

    private void EmitSkipUnlessCountedOrEmpty(int valueTemp, string skipLabel)
    {
        string emptyLabel = NewLabel("result_of_owned_parts_empty");
        EmitSkipUnlessPresent(valueTemp, emptyLabel);
        EmitSkipUnlessReferenceCounted(valueTemp, skipLabel);
        Emit(new IrInst.Label(emptyLabel));
    }

    // Walks a list to its first counted cell or its end, and jumps to the label when more than
    // MaxSharedCopyCells arena cells come before.
    private void EmitSkipUnlessShortArenaPrefix(int listTemp, string longLabel)
    {
        int cursorSlot = NewLocal();
        int budgetSlot = NewLocal();
        string nextLabel = NewLabel("arena_prefix_cell");
        string arenaLabel = NewLabel("arena_prefix_arena_cell");
        string shortLabel = NewLabel("arena_prefix_short");
        Emit(new IrInst.StoreLocal(cursorSlot, listTemp));
        int limitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(limitTemp, MaxSharedCopyCells + 1));
        Emit(new IrInst.StoreLocal(budgetSlot, limitTemp));

        Emit(new IrInst.Label(nextLabel));
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, cursorSlot));
        EmitSkipUnlessPresent(cellTemp, shortLabel);
        EmitSkipUnlessReferenceCounted(cellTemp, arenaLabel);
        Emit(new IrInst.Jump(shortLabel));

        Emit(new IrInst.Label(arenaLabel));
        int budgetTemp = NewTemp();
        Emit(new IrInst.LoadLocal(budgetTemp, budgetSlot));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int leftTemp = NewTemp();
        Emit(new IrInst.SubInt(leftTemp, budgetTemp, oneTemp));
        Emit(new IrInst.StoreLocal(budgetSlot, leftTemp));
        Emit(new IrInst.JumpIfFalse(leftTemp, longLabel));
        Emit(new IrInst.StoreLocal(cursorSlot, EmitCellWordLoad(cellTemp, 1)));
        Emit(new IrInst.Jump(nextLabel));
        Emit(new IrInst.Label(shortLabel));
    }
}
