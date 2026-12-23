using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The reference a cell inside a loop's returned list takes to a loop parameter (<c>if i == n then
/// Jobs(prev) :: acc else ..</c>, <c>[Jobs(prev), last]</c>), when the cell's type has a function field
/// the closure data gate declines. The result stays in the arena, no copy at the return takes the
/// reference over, and the exit releases the parameter's own reference alone. The cell that is the
/// result itself has a rule of its own (KeepLoopResultConstructorFieldRetainOwned), which asks for
/// tail position; an element of the result is found in the loop's body instead. Its reference gets an
/// owned slot, handed to the caller with the result (<c>GRC_NO_LOOPEXITCELLFIELD</c>).
/// </summary>
public sealed partial class Lowering
{
    // By loop, the last argument of every constructor applied as an element of a list it returns.
    private readonly Dictionary<TcoContext, HashSet<Expr>> _loopExitCells = new(ReferenceEqualityComparer.Instance);

    private bool KeepLoopExitCellFieldRetainOwned(IReadOnlyList<Expr> arguments, int retainedTemp, TypeRef fieldType)
    {
        if (!LoopExitCellFieldEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _tcoCtx is not { TmcShapePresent: false, Body: { } body } tco
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || _callArgumentRetainFrame is not null
            || ContainsUnresolvedLayoutType(Prune(fieldType), []))
        {
            return false;
        }

        if (!_loopExitCells.TryGetValue(tco, out HashSet<Expr>? cells))
        {
            cells = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
            CollectLoopExitCells(body, inList: false, cells);
            _loopExitCells[tco] = cells;
        }

        if (!cells.Contains(arguments[^1]))
        {
            return false;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        _ = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(fieldType));
        _ = _replacedCellFieldSlots.Add((_inst, ownedSlot));
        return true;
    }

    private static bool LoopExitCellFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITCELLFIELD") is null;

    private void CollectLoopExitCells(Expr expression, bool inList, HashSet<Expr> cells)
    {
        switch (expression)
        {
            case Expr.If iff:
                CollectLoopExitCells(iff.Then, inList, cells);
                CollectLoopExitCells(iff.Else, inList, cells);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectLoopExitCells(matchCase.Body, inList, cells);
                }

                break;
            case Expr.Let let:
                CollectLoopExitCells(let.Body, inList, cells);
                break;
            case Expr.LetRecursive let:
                CollectLoopExitCells(let.Body, inList, cells);
                break;
            case Expr.ListLit list:
                foreach (Expr element in list.Elements)
                {
                    CollectLoopExitCells(element, inList: true, cells);
                }

                break;
            case Expr.Cons cons:
                CollectLoopExitCells(cons.Head, inList: true, cells);
                CollectLoopExitCells(cons.Tail, inList, cells);
                break;
            case Expr.Call call when inList && BuildsClosureHolderCell(call):
                cells.Add(call.Arg);
                break;
        }
    }

    private bool BuildsClosureHolderCell(Expr.Call call)
        => CollectCallArgs(call, []) is Expr.Var constructor
            && _constructorSymbols.TryGetValue(constructor.Name, out ConstructorSymbol? symbol)
            && _typeSymbols.TryGetValue(symbol.ParentType, out TypeSymbol? type)
            && type.TypeParameters.Count == 0
            && RequestsClosureHolderResult(new TypeRef.TNamedType(type, []));
}
