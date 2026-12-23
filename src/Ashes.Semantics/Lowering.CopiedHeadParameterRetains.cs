using Ashes.Frontend;

namespace Ashes.Semantics;

// `go(i - 1)(s + "x")(Held(f)(s) :: acc)`: the counted cell stores a copy of the arena constructor,
// made as the cell is built, and the copy takes a reference of its own to the loop's parameter `s`.
// The one the constructor took stayed: a string leaked every round. The back edge withdraws the
// references a head took of its parameters where it copies the head itself, or where a chain's cell
// did (WithdrawLoopParameterRetainsOfCopiedChainHeads). A head copied for its list is noted now as
// well, and a constructor a branch built, or an element of a tuple head, is found through the join
// (GRC_NO_COPIEDHEADPARAMETERRETAINS).
public sealed partial class Lowering
{
    private static bool CopiedHeadParameterRetainsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COPIEDHEADPARAMETERRETAINS") is null;

    // While a cell's head is lowered: the arena values copied for the cell.
    private List<int>? _headsCopiedForCell;

    private readonly Dictionary<Expr, List<int>> _copiedHeadsByCell = new(ReferenceEqualityComparer.Instance);

    private T NotingCopiedHeads<T>(Expr.Cons cons, Func<T> lowerHead)
    {
        List<int>? outer = _headsCopiedForCell;
        _headsCopiedForCell = CopiedHeadParameterRetainsEnabled && _tcoCtx is not null && !_inCoroutineBody ? [] : null;
        try
        {
            T head = lowerHead();
            _ = _copiedHeadsByCell.Remove(cons);
            if (_headsCopiedForCell is { Count: > 0 } copied)
            {
                _copiedHeadsByCell[cons] = copied;
            }

            return head;
        }
        finally
        {
            _headsCopiedForCell = outer;
        }
    }

    // The chain is walked from the successor expression itself, as for the heads a chain's cells copied.
    private void WithdrawParameterRetainsOfCopiedHeads(PendingTcoReset info, int index)
    {
        if (!CopiedHeadParameterRetainsEnabled)
        {
            return;
        }

        HashSet<int> heldSlots = ParametersHeldToTheEnd(BackEdgeLoopParameters(info));
        HashSet<int> visited = [];
        _consHeadWithdrawLoop = info.Tco;
        for (Expr cell = info.ArgExpressions[index]; cell is Expr.Cons cons; cell = cons.Tail)
        {
            foreach (int head in _copiedHeadsByCell.GetValueOrDefault(cons) ?? [])
            {
                WithdrawParameterRetainsBehind(head, heldSlots, visited);
            }
        }

        _consHeadWithdrawLoop = null;
    }

    private void WithdrawParameterRetainsBehind(int temp, HashSet<int> heldSlots, HashSet<int> visited)
    {
        foreach (int cell in IsArenaCell(temp) ? [temp] : ArenaCellsJoinedInto(temp))
        {
            if (visited.Contains(cell))
            {
                continue;
            }

            WithdrawLoopParameterRetainsOfCell(cell, heldSlots, visited, keepPendingRetains: true);
            foreach (IrInst.StoreMemOffset element in _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cell).ToList())
            {
                WithdrawParameterRetainsBehind(element.Source, heldSlots, visited);
            }
        }
    }
}
