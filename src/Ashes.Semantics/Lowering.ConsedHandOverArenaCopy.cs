using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A loop that asks a callee for a result of a type with a function field
/// (<see cref="RequestsClosureHolderResult"/>) keeps the handed-over cell in an owned slot. A self
/// call that conses the name bound to that result onto an arena accumulator hands the cell to a
/// list whose cells own nothing: the slot may not release it while the list names it, and the next
/// iteration overwrites the slot, so the cell was never released. The accumulator cannot be placed
/// on the reference-counted heap either: its other elements are arena cells whose closures the
/// function type's admission declined.
/// Before such a self call's arguments are lowered, the kept cell is copied into the arena (the
/// kept constructors hold no function, and their fields are deep-copied), the name is rebound to
/// the copy, and the slot releases the cell. The successor then holds an arena value like the ones
/// the callee did not hand over (<c>GRC_NO_CONSEDHANDOVERARENACOPY</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ConsedHandOverArenaCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CONSEDHANDOVERARENACOPY") is null;

    // The call result each loop slot keeps when the callee handed it over, and the arena copies
    // this rule stored in place of one.
    private sealed class KeptClosureHolderResults
    {
        public Dictionary<int, int> ResultTemps { get; } = [];

        public HashSet<int> CopyTemps { get; } = [];
    }

    private readonly Dictionary<List<IrInst>, KeptClosureHolderResults> _keptClosureHolderResults = new(ReferenceEqualityComparer.Instance);

    private void NoteKeptClosureHolderResult(GeneralRcOwnedSlot owned, int resultTemp, TypeRef resultType)
    {
        if (!ConsedHandOverArenaCopyEnabled || owned.Loop is null || !RequestsClosureHolderResult(resultType))
        {
            return;
        }

        if (!_keptClosureHolderResults.TryGetValue(_inst, out KeptClosureHolderResults? kept))
        {
            kept = new KeptClosureHolderResults();
            _keptClosureHolderResults[_inst] = kept;
        }

        kept.ResultTemps[owned.Slot] = resultTemp;
    }

    private void CopyKeptHandOversNamedByArenaSuccessors(TcoContext tco, List<Expr> arguments)
    {
        if (!ConsedHandOverArenaCopyEnabled
            || tco.TmcShapePresent
            || tco.Body is not { } body
            || !_keptClosureHolderResults.TryGetValue(_inst, out KeptClosureHolderResults? kept))
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots.ToList())
        {
            if (!owned.Predecessor
                && ReferenceEquals(owned.Loop, tco)
                && owned.Binders is { Count: > 0 } binders
                && kept.ResultTemps.TryGetValue(owned.Slot, out int resultTemp)
                && Prune(owned.Type) is TypeRef.TNamedType named
                && ArenaSuccessorsNameTheWholeResult(tco, body, arguments, binders)
                && LetSlotsOfKeptResult(binders, resultTemp, kept.CopyTemps) is { } letSlots
                && ArenaCopyableKeptConstructors(named) is { } constructors)
            {
                EmitKeptHandOverArenaCopy(owned, named, constructors, letSlots, kept.CopyTemps);
            }
        }
    }

    // Some successor may hold the result through one of its names, none of them sits at a
    // parameter placed on the reference-counted heap (its normalization takes references of its
    // own), and nothing in the body is bound from a value reading those names: the cell reaches
    // the successors only through the names rebound here.
    private static bool ArenaSuccessorsNameTheWholeResult(TcoContext tco, Expr body, List<Expr> arguments, HashSet<string> binders)
    {
        List<string> parameters = tco.ParamNames;
        bool named = false;
        for (int position = 0; position < arguments.Count; position++)
        {
            Expr argument = arguments[position];
            if (!binders.Any(binder => FlowMentionsName(argument, binder, parameters, tco.FlowPolicy, 0)))
            {
                continue;
            }

            if (position >= tco.ParamSlots.Count
                || !tco.ParamPlacements.TryGetValue(tco.ParamSlots[position], out TcoParamPlacementState? placement)
                || placement.Current?.Representation == TcoPlacementRepresentation.RuntimeRc)
            {
                return false;
            }

            named = true;
        }

        return named && CollectDerivedNames(body, binders, parameters, tco.FlowPolicy).Count == binders.Count;
    }

    // The local slots of the names, each of which a let stored the call's result into and nothing
    // but this rule's copies since; null when a name is bound to anything else (a pattern's part
    // of the result, a shadowing binding).
    private List<int>? LetSlotsOfKeptResult(HashSet<string> binders, int resultTemp, HashSet<int> copyTemps)
    {
        List<int> slots = [];
        foreach (string binder in binders)
        {
            int slot = Lookup(binder) switch
            {
                Binding.Local local => local.Slot,
                Binding.Scheme { S.Quantified.Count: 0 } scheme => scheme.Slot,
                _ => -1,
            };
            if (slot < 0
                || !_inst.Exists(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot && store.Source == resultTemp)
                || _inst.Exists(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot && store.Source != resultTemp && !copyTemps.Contains(store.Source)))
            {
                return null;
            }

            slots.Add(slot);
        }

        return slots;
    }

    // The constructors a kept cell can be, when an arena copy of each is complete: no function
    // field, and every heap field deep-copied whole.
    private List<ConstructorSymbol>? ArenaCopyableKeptConstructors(TypeRef.TNamedType named)
    {
        List<WrappedResultConstructor> kept = WrappedOwnFieldKeptConstructors(named);
        if (kept.Count == 0 || kept.Exists(wrapper => wrapper.Tagless))
        {
            return null;
        }

        List<ConstructorSymbol> constructors = [];
        foreach (WrappedResultConstructor wrapper in kept)
        {
            ConstructorSymbol? constructor = named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == wrapper.Tag);
            if (constructor is null
                || IsTaglessConstructor(constructor)
                || !Enumerable.Range(0, constructor.Arity).All(index => IsArenaCopyableKeptField(InstantiateConstructorParameterType(constructor, index, named))))
            {
                return null;
            }

            constructors.Add(constructor);
        }

        return constructors;
    }

    private bool IsArenaCopyableKeptField(TypeRef fieldType)
    {
        TypeRef pruned = Prune(fieldType);
        return CanArenaReset(pruned)
            || (!MayHoldHiddenReference(pruned, new HashSet<string>(StringComparer.Ordinal)) && EmitDeepCopyIsComplete(pruned));
    }

    private void EmitKeptHandOverArenaCopy(GeneralRcOwnedSlot owned, TypeRef.TNamedType named, List<ConstructorSymbol> constructors, List<int> letSlots, HashSet<int> copyTemps)
    {
        string doneLabel = NewLabel("consed_hand_over_not_kept");
        string releaseLabel = NewLabel("consed_hand_over_copied");
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, owned.Slot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, cellTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, cellTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        int tagTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, cellTemp));
        List<string> labels = [];
        foreach (ConstructorSymbol constructor in constructors)
        {
            string label = NewLabel("consed_hand_over_constructor");
            labels.Add(label);
            int expectedTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(expectedTemp, GetConstructorTag(constructor)));
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, tagTemp, expectedTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, label));
        }

        Emit(new IrInst.Jump(doneLabel));
        for (int i = 0; i < constructors.Count; i++)
        {
            Emit(new IrInst.Label(labels[i]));
            int copyTemp = EmitArenaCopyOfKeptCell(cellTemp, named, constructors[i]);
            copyTemps.Add(copyTemp);
            foreach (int letSlot in letSlots)
            {
                Emit(new IrInst.StoreLocal(letSlot, copyTemp));
            }

            Emit(new IrInst.Jump(releaseLabel));
        }

        Emit(new IrInst.Label(releaseLabel));
        EmitGeneralRcOwnedSlotDrops([owned]);
        Emit(new IrInst.Label(doneLabel));
    }

    private int EmitArenaCopyOfKeptCell(int cellTemp, TypeRef.TNamedType named, ConstructorSymbol constructor)
    {
        int copyTemp = NewTemp();
        Emit(new IrInst.AllocAdt(copyTemp, GetConstructorTag(constructor), constructor.Arity));
        for (int index = 0; index < constructor.Arity; index++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, cellTemp, index));
            int copiedTemp = CanArenaReset(fieldType)
                ? fieldTemp
                : EmitDeepCopyBehindRelease(fieldTemp, fieldType, IrInst.CopyOutPurpose.ArenaResultBoundary);
            Emit(new IrInst.SetAdtField(copyTemp, index, copiedTemp));
        }

        return copyTemp;
    }
}
