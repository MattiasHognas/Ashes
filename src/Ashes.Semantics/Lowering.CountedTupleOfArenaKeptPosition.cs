namespace Ashes.Semantics;

/// <summary>
/// A tuple literal handed to a loop's next round that holds a counted closure of a type the closure
/// data gate declines (<c>let next = mk(i) in go(i - 1)((next, i))</c> beside a stored generic
/// thunk). The tuple is counted, since its closure is, while the parameter stays in the arena: no
/// tuple of the type can be normalized onto the counted heap. The parameter releases nothing, so
/// the tuple and the closure in it were left behind each round; so was such a tuple written inside
/// one that stays in the arena (<c>((next, i), f)</c>, <c>f</c> matched out of the parameter). The
/// tuple's reference goes onto a list beside the function, cut once no later round can reach the
/// tuple and released at the return unless the result does
/// (<c>GRC_NO_COUNTEDTUPLEOFARENAKEPTPOSITION</c>).
/// </summary>
public sealed partial class Lowering
{
    private void KeepCountedTuplesOfArenaKeptPositions(TcoContext tco, int[] successorTemps, TypeRef[] successorTypes)
    {
        if (!GeneralRcEnabled
            || _inCoroutineBody
            || Environment.GetEnvironmentVariable("GRC_NO_COUNTEDTUPLEOFARENAKEPTPOSITION") is not null)
        {
            return;
        }

        for (int ordinal = 0; ordinal < successorTemps.Length && ordinal < tco.ParamSlots.Count; ordinal++)
        {
            if (Prune(successorTypes[ordinal]) is TypeRef.TTuple tuple
                && !tco.IsRuntimeManagedSlot(tco.ParamSlots[ordinal]))
            {
                KeepCountedTupleBehindArenaPosition(successorTemps[ordinal], tuple);
            }
        }
    }

    // The tuple bound by a `let` before the call (`let t = (next, i) in go(i + 1)(t)`): the let
    // releases its own reference behind the call, and the one taken for the position is the tuple's
    // last (GRC_NO_RETAINEDLETTUPLEOFARENAKEPTPOSITION).
    private static bool RetainedLetTupleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDLETTUPLEOFARENAKEPTPOSITION") is null;

    private void KeepCountedTupleBehindArenaPosition(int tupleTemp, TypeRef.TTuple tuple)
    {
        if (!HoldsDeclinedClosedFunction(tuple))
        {
            return;
        }

        IrInst? definition = DefinitionOf(tupleTemp);
        if (definition is IrInst.RcDup { RuntimeManaged: true } && RetainedLetTupleEnabled && !StoredIntoOwnedSlot(tupleTemp))
        {
            KeepOwnerBehindArenaValue(tupleTemp, tuple, tupleTemp);
            return;
        }

        if (definition is not IrInst.Alloc cell)
        {
            return;
        }

        if (cell.RuntimeManaged)
        {
            if (!StoredIntoOwnedSlot(tupleTemp))
            {
                KeepOwnerBehindArenaValue(tupleTemp, tuple, tupleTemp);
            }

            return;
        }

        List<IrInst.StoreMemOffset> parts = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == tupleTemp)];
        foreach (IrInst.StoreMemOffset part in parts)
        {
            int index = part.OffsetBytes / 8;
            if (index < tuple.Elements.Count && Prune(tuple.Elements[index]) is TypeRef.TTuple inner)
            {
                KeepCountedTupleBehindArenaPosition(part.Source, inner);
            }
        }
    }

    // A function type the gate declines, as an element of the tuple or of a tuple in it.
    private bool HoldsDeclinedClosedFunction(TypeRef.TTuple tuple)
        => tuple.Elements.Any(element => Prune(element) switch
        {
            TypeRef.TTuple inner => HoldsDeclinedClosedFunction(inner),
            TypeRef.TFun function => DeclinedClosedFunctionType(function) is not null,
            _ => false,
        });
}
