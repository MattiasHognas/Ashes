namespace Ashes.Semantics;

// A constructor beside a closure of a declined type (`Pack(xs)(given (u) -> ..)`, xs a counted list)
// is built in the arena, and the reference its field took sits in an owned slot of the function.
// Returned, the constructor still points at the value, so the slot was left unreleased, and no caller
// knows of it. At the return, once the scopes that shared the value have released it, a value the
// slot alone owns is copied into the arena, the constructor's field set to the copy and the slot
// released, as a returned tuple's elements are copied. A value anything else still holds is left as
// it was: its copy could cost more than building it did (Lowering.SoleOwnerCopy.cs). The copy is taken
// only where the result is that very cell when the function returns: in a branch that returns
// something else, a name matched out of the cell may be what the result holds
// (GRC_NO_RETURNEDCONSTRUCTORFIELDCOPY).
public sealed partial class Lowering
{
    private void CopyOwnedFieldsOfReturnedConstructor(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCONSTRUCTORFIELDCOPY") is not null
            || !GeneralRcEnabled
            || !SoleOwnerCopyEnabled
            || (inLoop && !LoopExitConstructorFieldCopyEnabled)
            || _inCoroutineBody
            || Prune(resultType) is not TypeRef.TNamedType
            || IsRuntimeManagedResultTemp(resultTemp))
        {
            return;
        }

        List<int> results = [];
        int budget = 32;
        if (!CollectJoinSources(resultTemp, results, ref budget))
        {
            return;
        }

        // A constructor of one counted field is handed over whole to a caller that asks.
        HashSet<int> handedWhole = [.. WrappedResultConstructors(resultType).Select(wrapper => wrapper.Tag)];
        foreach (GeneralRcOwnedSlot owned in kept)
        {
            if (owned is { Predecessor: false, HandedOwnersOf: < 0, KeptOf: < 0 }
                && (owned.Loop is null || inLoop)
                && SoleReturnedConstructorField(owned, results, handedWhole) is { } field)
            {
                EmitReturnedConstructorFieldCopy(owned, field, resultTemp);
            }
        }
    }

    // A loop's exit that builds the constructor (<c>if i == n then Pr(Cell([text(i)]))(Cell([])) else
    // lp(i + 1)(n)</c>) is such a return too: the cell is one of the values the exits join, so it was
    // built on the way out, at most once, and the slot holds that turn's value. A cell built for a
    // successor is no exit value and is not taken (<c>GRC_NO_LOOPEXITCONSTRUCTORFIELDCOPY</c>).
    private static bool LoopExitConstructorFieldCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITCONSTRUCTORFIELDCOPY") is null;

    // Where the slot's value was stored, its only use, and the returned cell that store belongs to.
    private readonly record struct ReturnedCellStore(IrInst Store, int ResultCell);

    // The one instruction that stores a value into a cell, with that cell; the value is used nowhere
    // else but in the given number of other places.
    private (IrInst Store, int Cell)? SoleCellStoreOf(int value, int otherUses)
        => _inst.FindAll(instruction => instruction switch
        {
            IrInst.SetAdtField field => field.Source == value,
            IrInst.StoreMemOffset cell => cell.Source == value,
            _ => false,
        }) is [{ } store] && UseCountOfTemp(value) == otherUses + 1
            ? (store, store is IrInst.SetAdtField { Ptr: int holder } ? holder : ((IrInst.StoreMemOffset)store).BasePtr)
            : null;

    // `Full([s])(given (k) -> ..)`: the value sits in a cell of the constructor's field, not in the
    // field itself. Followed outwards through arena cells each stored in one place, the search ends at
    // a constructor the function returns (GRC_NO_RETURNEDCONSTRUCTORNESTEDCOPY).
    private ReturnedCellStore? SoleReturnedNestedCell(int value, List<int> results)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCONSTRUCTORNESTEDCOPY") is not null
            || SoleCellStoreOf(value, otherUses: 1) is not { } first)
        {
            return null;
        }

        int cell = first.Cell;
        for (int depth = 0; depth < 8; depth++)
        {
            IrInst? definition = DefinitionOf(cell);
            if (definition is IrInst.AllocAdt { RuntimeManaged: false } && results.Contains(cell))
            {
                return depth == 0 ? null : new ReturnedCellStore(first.Store, cell);
            }

            int ownStores = _inst.Count(instruction => instruction is IrInst.StoreMemOffset store && store.BasePtr == cell
                || instruction is IrInst.SetAdtField field && field.Ptr == cell);
            if (definition is not (IrInst.Alloc { RuntimeManaged: false } or IrInst.AllocAdt { RuntimeManaged: false })
                || SoleCellStoreOf(cell, ownStores) is not { } outer)
            {
                return null;
            }

            cell = outer.Cell;
        }

        return null;
    }

    private ReturnedCellStore? SoleReturnedConstructorField(GeneralRcOwnedSlot owned, List<int> results, HashSet<int> handedWhole)
    {
        TypeRef type = Prune(owned.Type);
        if (type is TypeRef.TFun
            || ContainsUnresolvedLayoutType(type, [])
            || !ArgumentArenaCopySharesNothing(type)
            || _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == owned.Slot).ToList() is not [{ Source: int value }])
        {
            return null;
        }

        return SoleCellStoreOf(value, otherUses: 1) is (IrInst.SetAdtField field, int holder)
            && results.Contains(holder)
            && DefinitionOf(holder) is IrInst.AllocAdt { RuntimeManaged: false } cell
                ? handedWhole.Contains(cell.Tag) ? null : new ReturnedCellStore(field, holder)
                : SoleReturnedNestedCell(value, results);
    }

    // The slot is empty on a path that did not build the cell, so the cell is compared behind it.
    private void EmitReturnedConstructorFieldCopy(GeneralRcOwnedSlot owned, ReturnedCellStore stored, int resultTemp)
    {
        string doneLabel = NewLabel("returned_constructor_field_kept");
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        EmitSkipUnlessReferenceCounted(valueTemp, doneLabel);
        int returnedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(returnedTemp, resultTemp, stored.ResultCell));
        Emit(new IrInst.JumpIfFalse(returnedTemp, doneLabel));
        EmitSkipUnlessSoleOwner(valueTemp, owned.Type, doneLabel);
        int copyTemp = EmitSharesNothingArenaCopy(valueTemp, owned.Type);
        Emit(stored.Store is IrInst.SetAdtField field
            ? field with { Source = copyTemp }
            : (IrInst.StoreMemOffset)stored.Store with { Source = copyTemp });
        EmitRuntimeManagedChildDrop(valueTemp, owned.Type);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        Emit(new IrInst.Label(doneLabel));
    }
}
