using Ashes.Frontend;

namespace Ashes.Semantics;

// An aggregate a loop's round builds of the loop's own closure parameter (`let t = (mk(n), b) in match t
// with | (f, g) -> if n <= 0 then t else go(n - 1)(b)(a)`) takes a reference to the closure. For a
// function type the closure data gate declines the aggregate stays in the arena, which releases
// nothing, and the loop releases its parameters' own references alone: a round's reference was left
// to nobody, on the round that leaves the loop as on one that goes on. It gets an owned slot of the
// round: the back edge releases it, or moves it onto a list beside the loop where a successor can hold
// the aggregate, and the return releases it unless the result reaches the aggregate, which hands it
// over. A let that renames the parameter (`let e = b in (mk(n), e)`) reads the same closure: the
// aggregate took no reference there, and the exit released the closure under a result naming it
// (GRC_NO_LOOPPARAMETERCLOSUREINARENACELL).
public sealed partial class Lowering
{
    private static bool LoopParameterClosureInArenaCellEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPPARAMETERCLOSUREINARENACELL") is null;

    private void KeepLoopParameterClosureBehindArenaHolder(LoweredValue element)
    {
        if ((_tcoCtx ?? _generalRcBackEdgeLoop) is { } tco
            && DefinitionOf(element.Temp) is IrInst.RcDup retain
            && LoopParameterClosureOfArenaCell(element.Type, counted: false) is { } function
            && LoopParameterSlotReadBy(retain.SourceTemp, tco) >= 0
            && !CollectsCallArgumentRetain(element.Temp)
            && !StoredIntoOwnedSlot(element.Temp))
        {
            KeepLoopParameterClosureForTheRound(element.Temp, function);
        }
    }

    private TypeRef.TFun? LoopParameterClosureOfArenaCell(TypeRef type, bool counted)
        => counted || !LoopParameterClosureInArenaCellEnabled || _inCoroutineBody ? null : DeclinedClosedFunctionType(type);

    private void KeepLoopParameterClosureForTheRound(int retainedTemp, TypeRef.TFun function)
    {
        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        KeepSlotForTheIteration(ownedSlot, ownedSlot, function, retainedTemp);
        _loopExitRetainOwners.Add((_inst, ownedSlot, retainedTemp));
    }

    // The closure parameter of the loop a let's name stands for.
    private Binding.Local? RenamedClosureLoopParameter(Expr element, TypeRef type)
        => _tcoCtx is { } tco
            && element is Expr.Var variable
            && Lookup(variable.Name) switch
            {
                Binding.Local local => local.Slot,
                Binding.Scheme scheme => scheme.Slot,
                _ => -1,
            } is >= 0 and int letSlot
            && !tco.ParamSlots.Contains(letSlot)
            && LoopParameterClosureOfArenaCell(type, counted: false) is not null
            && LoopParameterSlotStoredInto(letSlot, tco) is >= 0 and int slot
                ? new Binding.Local(slot, type)
                : null;

    // The parameter's slot a temp is read from, directly or out of the slot of a let that renames it.
    private int LoopParameterSlotReadBy(int temp, TcoContext tco)
        => DefinitionOf(temp) switch
        {
            IrInst.Borrow borrow => LoopParameterSlotReadBy(borrow.SourceTemp, tco),
            IrInst.LoadLocal load => tco.ParamSlots.Contains(load.Slot) ? load.Slot : LoopParameterSlotStoredInto(load.Slot, tco),
            _ => -1,
        };

    private int LoopParameterSlotStoredInto(int slot, TcoContext tco)
    {
        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        return stores.Count == 1 ? LoopParameterSlotReadBy(stores[0].Source, tco) : -1;
    }
}
