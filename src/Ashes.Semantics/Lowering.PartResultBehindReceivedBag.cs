namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A function answering with a part read out of a value (`match mks(i) with | x :: _ -> x
    // | [] -> st`, the head of the list a callee answered with) may return a cell the owners that
    // callee handed over own: a counted cell of a type whose other constructor holds the declined
    // closure. The owners are released behind a counted result, which is taken to own what it
    // holds, and this one has no reference of its own: the function returned a freed cell. Such a
    // result is copied into the arena first, constructor by constructor, where the constructor has
    // no function field and every field has a complete copy; a cell of any other constructor is
    // retained instead (GRC_NO_PARTRESULTBEHINDRECEIVEDBAG).
    private int CopyPartResultAheadOfReceivedBags(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_PARTRESULTBEHINDRECEIVEDBAG") is not null
            || Prune(resultType) is not TypeRef.TNamedType named
            || !IsMixedHolderResult(resultType)
            || !kept.Exists(owned => IsReceivedKeptOwnerBag(owned) || IsViewedOwnerBehindMixedHolder(owned))
            || !MayBePartReadOutOfAValue(resultTemp, [], []))
        {
            return resultTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string doneLabel = NewLabel("part_result_behind_bag_done");
        EmitSkipUnlessPresent(resultTemp, doneLabel);
        EmitSkipUnlessReferenceCounted(resultTemp, doneLabel);
        EmitSkipCallResultsOwnedBySlots(resultTemp, kept, doneLabel);
        foreach (ConstructorSymbol constructor in named.Symbol.Constructors.Where(constructor => HasCompleteArenaCopy(constructor, named)))
        {
            string otherLabel = NewLabel("part_result_behind_bag_other_constructor");
            int tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, resultTemp));
            int expectedTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(expectedTemp, GetConstructorTag(constructor)));
            int sameTagTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTagTemp, tagTemp, expectedTemp));
            Emit(new IrInst.JumpIfFalse(sameTagTemp, otherLabel));
            Emit(new IrInst.StoreLocal(resultSlot, EmitArenaCopyOfConstructorCell(resultTemp, constructor, named)));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(otherLabel));
        }

        Emit(new IrInst.RcDup(NewTemp(), resultTemp, RuntimeManaged: true));
        Emit(new IrInst.Label(doneLabel));
        int returnedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(returnedTemp, resultSlot));
        return returnedTemp;
    }

    private bool HasCompleteArenaCopy(ConstructorSymbol constructor, TypeRef.TNamedType named)
        => named.Symbol.Constructors.Count > 1
            && !named.Symbol.IsZeroCost
            && !IsTaglessConstructor(constructor)
            && Enumerable.Range(0, constructor.Arity).All(index =>
                Prune(InstantiateConstructorParameterType(constructor, index, named)) is TypeRef fieldType
                && (CanArenaReset(fieldType) || (fieldType is not TypeRef.TFun && EmitDeepCopyIsComplete(fieldType))));

    private int EmitArenaCopyOfConstructorCell(int cellTemp, ConstructorSymbol constructor, TypeRef.TNamedType named)
    {
        var fieldTemps = new int[constructor.Arity];
        for (int index = 0; index < constructor.Arity; index++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, cellTemp, index));
            fieldTemps[index] = CanArenaReset(fieldType) ? fieldTemp : EmitDeepCopy(fieldTemp, fieldType);
        }

        int copyTemp = NewTemp();
        Emit(new IrInst.AllocAdt(copyTemp, GetConstructorTag(constructor), constructor.Arity));
        for (int index = 0; index < constructor.Arity; index++)
        {
            Emit(new IrInst.SetAdtField(copyTemp, index, fieldTemps[index]));
        }

        return copyTemp;
    }

    private bool MayBePartReadOutOfAValue(int temp, HashSet<int> seenTemps, HashSet<int> seenSlots)
    {
        if (!seenTemps.Add(temp))
        {
            return false;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.LoadMemOffset or IrInst.GetAdtField:
                return true;
            case IrInst.Borrow borrow:
                return MayBePartReadOutOfAValue(borrow.SourceTemp, seenTemps, seenSlots);
            case IrInst.RcDup { RuntimeManaged: false } marker:
                return MayBePartReadOutOfAValue(marker.SourceTemp, seenTemps, seenSlots);
            case IrInst.LoadLocal load when seenSlots.Add(load.Slot):
                foreach (IrInst instruction in _inst)
                {
                    if (instruction is IrInst.StoreLocal store
                        && store.Slot == load.Slot
                        && MayBePartReadOutOfAValue(store.Source, seenTemps, seenSlots))
                    {
                        return true;
                    }
                }

                return false;
            case IrInst.CallClosure call:
                return PartResultThroughCallEnabled && !IsRuntimeManagedResultTemp(call.Target);
            default:
                return false;
        }
    }

    // A callee may answer with the part it was handed or captured (`let recursive inner j a = if j == 2
    // then a else inner(j + 1)(if j == 0 then q else a) in inner(0)(st)`, `q` the matched head, or
    // `pick(mks(i))` returning the head). Where it hands a counted result over, an owned slot holds the
    // result and is left to the rules for it; a counted result no slot holds has no reference of its
    // own (GRC_NO_PARTRESULTTHROUGHCALL).
    private static bool PartResultThroughCallEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PARTRESULTTHROUGHCALL") is null;

    private void EmitSkipCallResultsOwnedBySlots(int resultTemp, List<GeneralRcOwnedSlot> kept, string doneLabel)
    {
        if (!PartResultThroughCallEnabled)
        {
            return;
        }

        HashSet<int> callTargets = [.. _inst.OfType<IrInst.CallClosure>().Select(call => call.Target)];
        HashSet<int> callResultSlots = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => callTargets.Contains(store.Source)).Select(store => store.Slot)];
        foreach (GeneralRcOwnedSlot owned in kept.Where(owned => callResultSlots.Contains(owned.Slot)))
        {
            int ownedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownedTemp, owned.Slot));
            int otherTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(otherTemp, ownedTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(otherTemp, doneLabel));
        }
    }
}
