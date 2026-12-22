using Ashes.Frontend;

namespace Ashes.Semantics;

// A self-call whose closure argument is an `if` choosing between a closure literal and the
// parameter itself (`let g = if i % 2 == 0 then f else given (k) -> .. in go(g)(i - 1)`) rebuilds the
// position as a fresh closure wherever it changes it, as a self-call handing the parameter on
// beside one passing a literal does (FreshClosureRebuildAfter): the position is placed on the
// reference-counted heap, the literal is copied there at the back edge and its captures are
// released behind it, instead of the chain staying in the loop's arena with the let owners it
// borrows never released (GRC_NO_FRESHCLOSUREJOIN).
public sealed partial class Lowering
{
    private enum FreshClosureJoin
    {
        None,
        OwnParameter,
        Fresh,
    }

    private static bool FreshClosureJoinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHCLOSUREJOIN") is null;

    private static bool IsFreshClosureRebuildOrJoin(Expr structural, int position, IReadOnlyDictionary<string, int> parameterScope)
        => IsFreshClosureRebuildExpr(structural) || FreshClosureJoinShape(structural, position, parameterScope) == FreshClosureJoin.Fresh;

    private static FreshClosureJoin FreshClosureJoinShape(Expr expression, int position, IReadOnlyDictionary<string, int> parameterScope)
    {
        if (!FreshClosureJoinEnabled)
        {
            return FreshClosureJoin.None;
        }

        switch (expression)
        {
            case Expr.Lambda:
                return FreshClosureJoin.Fresh;
            case Expr.Var variable when parameterScope.TryGetValue(variable.Name, out int ordinal) && ordinal == position:
                return FreshClosureJoin.OwnParameter;
            case Expr.If conditional:
                FreshClosureJoin then = FreshClosureJoinShape(conditional.Then, position, parameterScope);
                FreshClosureJoin otherwise = FreshClosureJoinShape(conditional.Else, position, parameterScope);
                return then == FreshClosureJoin.None || otherwise == FreshClosureJoin.None
                    ? FreshClosureJoin.None
                    : then == FreshClosureJoin.Fresh || otherwise == FreshClosureJoin.Fresh ? FreshClosureJoin.Fresh : FreshClosureJoin.OwnParameter;
            default:
                return FreshClosureJoin.None;
        }
    }
}
