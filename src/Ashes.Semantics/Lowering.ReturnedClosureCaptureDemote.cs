namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A function returning an arena closure literal of its body that captures an owned counted value
    // of the function (`let expanded = expandCases(cases) in given (p) -> render(expanded)`, a type
    // copy where the inner call's result is a counted contract list) left the owned slot to leak: the
    // result reaches it, and a copy of the closure owning its captures is declined when another
    // capture has no normalizer. The value moves into the arena instead: right before the return,
    // the capture field still holding the slot's counted value is overwritten with an arena copy
    // sharing nothing with it, and the slot is released. The closure stays the arena value it was
    // and reads a copy living as long as it does. Only when nothing else the closure captures can
    // hold a part of the value (`GRC_NO_RETURNEDCLOSURECAPTUREDEMOTE`).
    private static bool ReturnedClosureCaptureDemoteEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCLOSURECAPTUREDEMOTE") is null;

    // A capture that may hold a part of the demoted value is copied with it, its owned slot released
    // when it held its own reference (`GRC_NO_RETURNEDCLOSUREPARTCAPTURECOPY`).
    private static bool ReturnedClosurePartCaptureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCLOSUREPARTCAPTURECOPY") is null;

    private void DemoteOwnedCapturesOfReturnedClosure(int bodyTemp, TypeRef resultType, bool loop)
    {
        if (!ReturnedClosureCaptureDemoteEnabled
            || !GeneralRcEnabled
            || loop
            || resultType is not TypeRef.TFun
            || _generalRcOwnedSlots.Count == 0
            || IsRuntimeManagedResultTemp(bodyTemp)
            || ReturnedArenaClosureLiteral(bodyTemp, 0) is not { } make
            || !_closureCaptureBindings.TryGetValue(make.FuncLabel, out IReadOnlyList<(Binding? Binding, string? FunctionLabel)>? captures)
            || !_closureLayoutsByLabel.TryGetValue(make.FuncLabel, out (IReadOnlyList<string> Captures, int Records) layout)
            || layout.Records != 0
            || layout.Captures.Count != captures.Count)
        {
            return;
        }

        HashSet<int> unreachedSlots = SlotsReturnedClosureDoesNotReach(bodyTemp, resultType);
        for (int index = 0; index < captures.Count; index++)
        {
            if (ReturnedClosureClosureCaptureType(captures, index) is { } closureType)
            {
                foreach (GeneralRcOwnedSlot owned in OwnedSlotsOfType(closureType).Where(owned => !unreachedSlots.Contains(owned.Slot)))
                {
                    EmitOwnedClosureCaptureDemote(make.EnvPtrTemp, index * 8, owned, closureType);
                }

                continue;
            }

            List<(int Offset, TypeRef Type)> partCopies = [];
            if (captures[index].Binding is not { } binding
                || Prune(binding.Type) is not { } captureType
                || !ArenaCopySharesNothingValue(captureType)
                || !OtherCapturesHoldNoPart(captures, index, captureType, partCopies))
            {
                continue;
            }

            foreach (GeneralRcOwnedSlot owned in OwnedSlotsOfType(captureType).Where(owned => !unreachedSlots.Contains(owned.Slot)))
            {
                EmitOwnedCaptureDemote(make.EnvPtrTemp, index * 8, owned, captureType, partCopies);
            }
        }
    }

    // The owned slots the closure is not made from: the exit releases them behind it. A slot of a
    // capture's type is not always the capture's (`let expanded = expandCases(cases)(environment)([])
    // in given (prefix) -> prefix + render(cases)`, both lists of one type), and the copy stored into
    // the capture field where the two are the same value made the closure reach the slot
    // (GRC_NO_UNREACHEDSLOTNOTDEMOTED).
    private HashSet<int> SlotsReturnedClosureDoesNotReach(int bodyTemp, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_UNREACHEDSLOTNOTDEMOTED") is null
            ? [.. OwnedSlotsOutOfResultReach(bodyTemp, resultType, _generalRcOwnedSlots).Select(owned => owned.Slot)]
            : [];

    // A counted closure the returned closure captures from an owned slot (a closure handed through a
    // generic identity, `let f = same(mk(n)) in given (u) -> f(u)`, waits in the slot of the
    // reference handed to the call) is demoted the same way: the capture field gets the arena copy
    // running the twin of the closure's label (Lowering.ArenaClosureTwin.cs) and the slot's closure
    // is released. A closure's environment may hold anything, so only when every other capture holds
    // no heap value; where the dispatcher has no copy, the field and the slot stay as they were
    // (`GRC_NO_RETURNEDCLOSURECLOSURECAPTUREDEMOTE`).
    private TypeRef? ReturnedClosureClosureCaptureType(IReadOnlyList<(Binding? Binding, string? FunctionLabel)> captures, int index)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCLOSURECLOSURECAPTUREDEMOTE") is not null
            || !ArenaClosureTwinEnabled
            || captures[index].Binding is not { } binding
            || Prune(binding.Type) is not TypeRef.TFun closureType
            || HasFreeTypeVariables(closureType)
            || ContainsUnresolvedLayoutType(closureType, []))
        {
            return null;
        }

        for (int other = 0; other < captures.Count; other++)
        {
            if (other != index && !CaptureHoldsNoHeapValue(captures[other]))
            {
                return null;
            }
        }

        return closureType;
    }

    private bool CaptureHoldsNoHeapValue((Binding? Binding, string? FunctionLabel) capture)
        => capture.Binding is { } binding
            && (capture.FunctionLabel is { } label
                ? IsStaticClosureLabel(label)
                : CanArenaReset(binding.Type));

    // Where the capture field holds the slot's counted closure and the dispatcher copies it: the field
    // gets the copy, the slot's closure is released and the slot cleared.
    private void EmitOwnedClosureCaptureDemote(int environmentTemp, int offset, GeneralRcOwnedSlot owned, TypeRef type)
    {
        int fieldTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(fieldTemp, environmentTemp, offset));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        string doneLabel = NewLabel("rc_closure_closure_capture_demote_done");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, fieldTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(type), zeroTemp, valueTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, doneLabel));
        Emit(new IrInst.StoreMemOffset(environmentTemp, offset, copyTemp));
        EmitRuntimeManagedChildDrop(valueTemp, type);
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    // The function's owned slots of this type, outside loops.
    private List<GeneralRcOwnedSlot> OwnedSlotsOfType(TypeRef type)
        => [.. _generalRcOwnedSlots.Where(owned => !owned.Predecessor
            && owned.Loop is null
            && string.Equals(Pretty(Prune(owned.Type)), Pretty(Prune(type)), StringComparison.Ordinal))];

    // The arena closure the temp holds: made here, or stored once into the slot it is loaded from.
    private IrInst.MakeClosure? ReturnedArenaClosureLiteral(int temp, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is IrInst.MakeClosure { RuntimeManaged: false } make)
        {
            return make;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot } || depth > 4)
        {
            return null;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        return stores.Count == 1 ? ReturnedArenaClosureLiteral(stores[0].Source, depth + 1) : null;
    }

    // Where the capture field holds the slot's counted value: the field gets the arena copy and the
    // slot's value is released, the slot cleared.
    private void EmitOwnedCaptureDemote(int environmentTemp, int offset, GeneralRcOwnedSlot owned, TypeRef type, List<(int Offset, TypeRef Type)> partCopies)
    {
        int fieldTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(fieldTemp, environmentTemp, offset));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        string doneLabel = NewLabel("rc_closure_capture_demote_done");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, fieldTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.StoreMemOffset(environmentTemp, offset, EmitSharesNothingArenaCopy(valueTemp, type)));
        foreach ((int partOffset, TypeRef partType) in partCopies)
        {
            EmitCountedCaptureArenaCopy(environmentTemp, partOffset, partType);
        }

        EmitRuntimeManagedChildDrop(valueTemp, Prune(owned.Type));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    // A capture field holding a counted value gets its arena copy; the value is a part of the value
    // being released, or owned elsewhere and left to its owner.
    private void EmitCountedCaptureArenaCopy(int environmentTemp, int offset, TypeRef type)
    {
        int fieldTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(fieldTemp, environmentTemp, offset));
        string doneLabel = NewLabel("rc_closure_part_capture_copy_done");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, fieldTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, fieldTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.StoreMemOffset(environmentTemp, offset, EmitSharesNothingArenaCopy(fieldTemp, type)));
        foreach (GeneralRcOwnedSlot owned in OwnedSlotsOfType(type))
        {
            int ownedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownedTemp, owned.Slot));
            string keptLabel = NewLabel("rc_closure_part_capture_owner_kept");
            int ownerTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(ownerTemp, ownedTemp, fieldTemp));
            Emit(new IrInst.JumpIfFalse(ownerTemp, keptLabel));
            EmitRuntimeManagedChildDrop(fieldTemp, type);
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            Emit(new IrInst.Label(keptLabel));
        }

        Emit(new IrInst.Label(doneLabel));
    }

    // Every capture but the one at `index` is a value whose type holds no heap part of the
    // captured value's type, a known function whose own captures are, recursively, the same, or a
    // value that may hold such a part (`first` read out of the list) whose own arena copy shares
    // nothing with it: those are copied too, before the value is released.
    private bool OtherCapturesHoldNoPart(IReadOnlyList<(Binding? Binding, string? FunctionLabel)> captures, int index, TypeRef valueType, List<(int Offset, TypeRef Type)> partCopies)
    {
        HashSet<string> parts = new(StringComparer.Ordinal);
        CollectHeapPartTypes(valueType, parts);
        HashSet<string> visiting = new(StringComparer.Ordinal);
        for (int other = 0; other < captures.Count; other++)
        {
            if (other == index || CaptureHoldsNoPart(captures[other], parts, visiting))
            {
                continue;
            }

            if (!ReturnedClosurePartCaptureCopyEnabled
                || captures[other] is not { Binding: { } binding, FunctionLabel: null }
                || Prune(binding.Type) is TypeRef.TFun or TypeRef.TVar or TypeRef.TTypeParam
                || !ArenaCopySharesNothingValue(binding.Type))
            {
                return false;
            }

            partCopies.Add((other * 8, Prune(binding.Type)));
        }

        return true;
    }

    private bool CaptureHoldsNoPart((Binding? Binding, string? FunctionLabel) capture, HashSet<string> parts, HashSet<string> visiting)
    {
        if (capture.Binding is not { } binding)
        {
            return false;
        }

        if (capture.FunctionLabel is { } label)
        {
            return !visiting.Add(label) || KnownFunctionCapturesHoldNoPart(label, parts, visiting);
        }

        return !TypeMayHoldPart(binding.Type, parts);
    }

    private bool KnownFunctionCapturesHoldNoPart(string label, HashSet<string> parts, HashSet<string> visiting)
    {
        if (!_closureLayoutsByLabel.TryGetValue(label, out (IReadOnlyList<string> Captures, int Records) layout))
        {
            return false;
        }

        if (layout.Captures.Count == 0 && layout.Records == 0)
        {
            return true;
        }

        return layout.Records == 0
            && _closureCaptureBindings.TryGetValue(label, out IReadOnlyList<(Binding? Binding, string? FunctionLabel)>? captures)
            && captures.Count == layout.Captures.Count
            && captures.All(capture => CaptureHoldsNoPart(capture, parts, visiting));
    }

    // The heap types a value of this type is made of: itself, and every list, tuple, named type and
    // string inside it.
    private void CollectHeapPartTypes(TypeRef type, HashSet<string> parts)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned) && pruned is not (TypeRef.TTuple or TypeRef.TNamedType) || !parts.Add(Pretty(pruned)))
        {
            return;
        }

        switch (pruned)
        {
            case TypeRef.TList list:
                CollectHeapPartTypes(list.Element, parts);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    CollectHeapPartTypes(element, parts);
                }

                break;
            case TypeRef.TNamedType named:
                foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
                {
                    for (int field = 0; field < constructor.Arity; field++)
                    {
                        CollectHeapPartTypes(InstantiateConstructorParameterType(constructor, field, named), parts);
                    }
                }

                break;
        }
    }

    // Whether a value of this type may hold one of the parts: a function value or an unresolved type
    // always may.
    private bool TypeMayHoldPart(TypeRef type, HashSet<string> parts)
    {
        TypeRef pruned = Prune(type);
        if (pruned is TypeRef.TFun or TypeRef.TVar or TypeRef.TTypeParam || parts.Contains(Pretty(pruned)))
        {
            return true;
        }

        return pruned switch
        {
            TypeRef.TList list => TypeMayHoldPart(list.Element, parts),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => TypeMayHoldPart(element, parts)),
            TypeRef.TNamedType named => named.TypeArgs.Any(argument => TypeMayHoldPart(argument, parts))
                || NamedFieldsMayHoldPart(named, parts, new HashSet<string>(StringComparer.Ordinal)),
            _ => false,
        };
    }

    private bool NamedFieldsMayHoldPart(TypeRef.TNamedType named, HashSet<string> parts, HashSet<string> visiting)
    {
        // A non-regular type's instantiations never repeat by name: the walk would not end.
        if (IsNonRegularRecursiveType(named))
        {
            return true;
        }

        if (!visiting.Add(Pretty(named)))
        {
            return false;
        }

        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            for (int field = 0; field < constructor.Arity; field++)
            {
                TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, field, named));
                if (fieldType is TypeRef.TFun or TypeRef.TVar or TypeRef.TTypeParam
                    || parts.Contains(Pretty(fieldType))
                    || (fieldType is TypeRef.TNamedType inner ? NamedFieldsMayHoldPart(inner, parts, visiting) : TypeMayHoldPart(fieldType, parts)))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
