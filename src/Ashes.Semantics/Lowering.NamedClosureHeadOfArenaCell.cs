using Ashes.Frontend;

namespace Ashes.Semantics;

// A list cell or a tuple that leaves its function holding a closure a let owns (`let f = mk(n) in
// [f]`) takes a reference of its own, since the let releases the closure on the way out. For a
// function type the closure data gate declines the holder stays in the arena, which releases
// nothing, and the return looks for the closure only in the slots of call results, which the let has
// emptied: the reference was left to nobody. It goes onto a list of owners beside the function,
// released at the return unless the result reaches the closure, and handed on with a result that
// does. One reference serves every cell naming the closure (`[f, f, f]`): the others are given back
// as they are taken, so nothing the closure captured is copied and nothing is kept for each cell
// (GRC_NO_NAMEDCLOSUREARENAHEAD).
public sealed partial class Lowering
{
    private static bool NamedClosureArenaHeadEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NAMEDCLOSUREARENAHEAD") is null;

    // The list slot keeping each let's closure for the arena cells that name it.
    private readonly Dictionary<OwnershipInfo, int> _namedClosureOwnerLists = new(ReferenceEqualityComparer.Instance);

    // The references the lists settle: no other rule releases them.
    private readonly Dictionary<object, HashSet<int>> _namedClosureReferencesKept = NewFunctionTempNotes();

    // Keeps the reference an arena holder's element just took of a let's closure and of nothing else.
    private void KeepNamedClosureBehindArenaHolder(Expr source, LoweredValue element)
    {
        KeepLoopParameterClosureBehindArenaHolder(element);
        if (!NamedClosureArenaHeadEnabled
            || source is not Expr.Var variable
            || LookupOwnedValue(variable.Name) is not { RuntimeManaged: true, PerceusPatternOwner: false, IsResource: false, IsResourceBearing: false } owner
            || DefinitionOf(element.Temp) is not IrInst.RcDup { RuntimeManaged: true }
            || CollectsCallArgumentRetain(element.Temp)
            || StoredIntoOwnedSlot(element.Temp)
            || DeclinedClosedFunctionType(element.Type) is not { } function
            || _inst.OfType<IrInst.StoreLocal>().LastOrDefault(store => store.Slot == owner.Slot) is not { Source: int closureTemp })
        {
            return;
        }

        NoteFunctionTemp(_namedClosureReferencesKept, element.Temp);
        bool first = !_namedClosureOwnerLists.TryGetValue(owner, out int listSlot);
        if (first)
        {
            listSlot = NewLocal();
            _namedClosureOwnerLists[owner] = listSlot;
        }

        string pushLabel = NewLabel("named_closure_not_kept");
        string doneLabel = NewLabel("named_closure_kept");
        int listTemp = NewTemp();
        Emit(new IrInst.LoadLocal(listTemp, listSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, listTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, pushLabel));
        int keptTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(keptTemp, listTemp, 0));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, keptTemp, element.Temp));
        Emit(new IrInst.JumpIfFalse(sameTemp, pushLabel));
        Emit(new IrInst.RcDrop(element.Temp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(pushLabel));
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, element.Temp));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, listTemp));
        Emit(new IrInst.StoreLocal(listSlot, cellTemp));
        Emit(new IrInst.Label(doneLabel));
        if (first)
        {
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(listSlot, new TypeRef.TList(function), Loop: null, Branches: [], HandedOwnersOf: closureTemp));
        }
    }

    private TypeRef.TFun? DeclinedClosedFunctionType(TypeRef type)
        => ResolveTypeDeep(type) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && !ContainsUnresolvedLayoutType(function, [])
            && !IsClosureTypeAdmitted(function)
                ? function
                : null;
}
