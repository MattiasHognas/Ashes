using Ashes.Frontend;

namespace Ashes.Semantics;

// An arm consing onto the function's own result moves that result's reference into its copy at the
// join. The cons may lie behind another choice whose remaining branches go on with the loop (`let s =
// .. in if n == 3 then go(n - 1)(Some(s)) else f :: go(n - 1)(Some(s))`): those never reach the join,
// so the arm's value is the cons all the same. Taken as an unknown value, the arm was copied at the
// return with a second reference to the result, and the first was released by nobody
// (GRC_NO_CONSBESIDEBACKEDGE).
public sealed partial class Lowering
{
    private static bool ConsBesideBackEdgeEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSBESIDEBACKEDGE") is null;

    // The expression an arm's value comes from: the body of its lets, and in a loop the one branch
    // of a choice that is not the function's own call.
    private Expr ResultBesideBackEdges(Expr body, string label)
    {
        while (true)
        {
            switch (body)
            {
                case Expr.Let let:
                    body = let.Body;
                    break;
                case Expr.If conditional when OnlyResultBranch([conditional.Then, conditional.Else], label) is { } branch:
                    body = branch;
                    break;
                case Expr.Match match when OnlyResultBranch([.. match.Cases.Select(matchCase => matchCase.Body)], label) is { } branch:
                    body = branch;
                    break;
                default:
                    return body;
            }
        }
    }

    private Expr? OnlyResultBranch(IReadOnlyList<Expr> branches, string label)
    {
        if (!ConsBesideBackEdgeEnabled || _tcoCtx is null)
        {
            return null;
        }

        List<Expr> results = [.. branches.Where(branch => !IsBackEdgeBranch(branch, label))];
        return results.Count == 1 ? results[0] : null;
    }

    private bool IsBackEdgeBranch(Expr branch, string label)
    {
        while (branch is Expr.Let let)
        {
            branch = let.Body;
        }

        return IsFullSelfCall(branch, label);
    }

    // The type of a join whose first branch leaves it open (`[]`) and whose other branch, behind a
    // choice with a back edge, was not lowered against it: the branches have one type once the
    // function is generalized, so the resolved one is the join's. Read as open, its variable counted
    // as one no value has, and an arm's elements were copied as scalars.
    private TypeRef KnownJoinType(TypeRef resultType, List<JoinArm> reaching)
    {
        if (!ConsBesideBackEdgeEnabled || resultType is not TypeRef.TList || !ContainsUnresolvedLayoutType(resultType, []))
        {
            return resultType;
        }

        return reaching.Select(arm => Prune(arm.Type)).FirstOrDefault(type => type is TypeRef.TList && !ContainsUnresolvedLayoutType(type, []))
            ?? resultType;
    }

    // The stores of a slot a value can be read from: a branch that went back to the loop's start
    // stores nothing that is ever read.
    private List<IrInst.StoreLocal> ReachingStores(int slot)
        => [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot && !(ConsBesideBackEdgeEnabled && IsOwnershipNeutralTemp(store.Source)))];
}
