using Ashes.Frontend;

namespace Ashes.Semantics;

// `let recursive called n a b = let t = (mk(n), b) in match t with | (f, g) -> if n <= 0 then (f, g)
// else called(n - 1)(b)(a)`: the loop's whole body is a `let` binding an arena cell that owns the
// references its children hold. The back edge releases them, and the copy of a join does it for a
// `let` inside an arm; the exit of a `let` around all arms has no such join. Its result is made
// counted at the loop's return, and one reference stayed behind for each call of the loop. Behind
// a result that holds references of its own, the cells of the `let`s the body opens with are
// released there, each only where its construction took references: the loop's retains are settled
// by then (GRC_NO_LOOPBODYLETCELLRELEASE).
public sealed partial class Lowering
{
    // The cells a scope's end released before it gave its arena back.
    private readonly HashSet<SuccessorLetCell> _letCellsReleasedAtScopeEnd = new(ReferenceEqualityComparer.Instance);

    private void ReleaseLetCellsOfLoopBody(Expr.Lambda lam, TcoContext? tco, TypeRef bodyType, bool bodyRuntimeManaged)
    {
        if (tco is null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !(bodyRuntimeManaged || HoldsNoPartOfSuccessorLet(bodyType))
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPBODYLETCELLRELEASE") is not null)
        {
            return;
        }

        for (Expr body = GetInnermostBody(lam); body is Expr.Let let; body = let.Body)
        {
            if (!_successorLetCellsByLet.TryGetValue(let, out List<SuccessorLetCell>? bound))
            {
                continue;
            }

            foreach (SuccessorLetCell cell in CellsBoundByLoop(bound, tco))
            {
                if (IsSuccessorLetCellType(cell.Type)
                    && !_letCellsReleasedAtScopeEnd.Contains(cell)
                    && CellOutlivesStore(cell.Slot, _inst.Count - 1))
                {
                    int cellTemp = NewTemp();
                    Emit(new IrInst.LoadLocal(cellTemp, cell.Slot));
                    foreach (TypeRef type in TuplePartsApart(cell.Type))
                    {
                        ReleaseOwnedPartsOfCell(cellTemp, cellTemp, type, tco, []);
                    }
                }
            }
        }
    }
}
