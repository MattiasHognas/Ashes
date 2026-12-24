using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A <c>let</c> bound to an arena cell through a choice or an inner <c>let</c> (<c>let a = (if i % 2 ==
/// 0 then Run(name = "q", go = st.go) else st) in loop(i + 1)(inner(0)(a))</c>). The retains noted for the
/// cell went to the owner of the <c>let</c> only where the <c>let</c> named the cell itself, so the
/// reference to the part of the state stayed with the cell. Each cell that may be the value, held by
/// nothing else, puts its retains in locals of their own, zero on the paths that built another value.
/// The <c>let</c> reads them where it binds the value, and its owner releases what it read as it does
/// the retains of a cell named directly (<c>GRC_NO_CHOSENLETCELLOWNER</c>).
/// </summary>
public sealed partial class Lowering
{
    // The retain a temp read at a let's binding holds, by function.
    private readonly Dictionary<(object Function, int Temp), int> _retainsReadAtLetBinding = [];

    // The retain itself, for one read at a let's binding.
    private int CellRetainOf(int temp)
        => _retainsReadAtLetBinding.GetValueOrDefault((TempNoteScopeKey, temp), temp);

    // A `let` whose name is itself a successor (`let ty = if .. then TFun([prev, other])(prev) else
    // TVar(k) in loop(k - 1)(ty)(prev)`), of a type whose copy borrows the cell's children: the copy
    // withdraws the cell's retains or releases them behind it, and a local of their own would hide
    // them from it (GRC_NO_CHOSENLETCELLHANDEDON).
    private bool IsChosenCellHandedToBorrowingCopy(Expr.Let let, TypeRef type)
        => _tcoCtx is { } loop
            && Environment.GetEnvironmentVariable("GRC_NO_CHOSENLETCELLHANDEDON") is null
            && Prune(type) is TypeRef.TNamedType named
            && !SuccessorOwnsItsChildren(named, null)
            && PassesNameToTailSelfCall(let.Body, let.Name, loop.SelfName, loop.ParamCount);

    private List<(int Temp, TypeRef Type)>? TakeRetainsOfChosenLetCells(int valueTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CHOSENLETCELLOWNER") is not null
            || _inCoroutineBody
            || _arenaCellRetains.Count == 0)
        {
            return null;
        }

        List<(int Temp, TypeRef Type)> read = [];
        foreach (int cell in ArenaCellsJoinedInto(valueTemp))
        {
            if (!_arenaCellRetains.TryGetValue((TempNoteScopeKey, cell), out List<(int Temp, TypeRef Type)>? retains) || !IsHeldByJoinAlone(cell))
            {
                continue;
            }

            _ = _arenaCellRetains.Remove((TempNoteScopeKey, cell));
            foreach ((int temp, TypeRef type) in retains)
            {
                int slot = KeepRetainInSlot(temp);
                int heldTemp = NewTemp();
                Emit(new IrInst.LoadLocal(heldTemp, slot));
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                Emit(new IrInst.StoreLocal(slot, zeroTemp));
                _retainsReadAtLetBinding[(TempNoteScopeKey, heldTemp)] = CellRetainOf(temp);
                read.Add((heldTemp, type));
            }
        }

        return read.Count > 0 ? read : null;
    }

    // Whether the slot was stored from the cell, directly or through the slot of a choice.
    private bool ReachesSlot(int cell, int slot)
        => IsStoredInSlot(cell, slot)
            || _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList().Exists(store => ArenaCellsJoinedInto(store.Source).Contains(cell));
}
