namespace Ashes.Semantics;

// A counted closure made in one branch over an owner bound before the branch (`let names = churn(5)
// ([]) in if v == 0 then Act(given (x) -> x + size(names)) else Num(size(names))`) took the owner over
// without a retain, which marks the owner as gone for the whole function: no other branch released
// it, nor retained it for a cell of its own. Such a closure takes a reference of its own, and the
// owner stays with its scope, which releases it on every path (GRC_NO_CONDITIONALCAPTURERETAINS).
//
// An `if` settles such a move by itself: the branch that did not take the owner over releases it
// (SettleClosureBranchMoves). The closure takes the owner over there, which costs no retain, unless
// a match arm lies between the owner and the closure, whose other arms no `if` answers for.
public sealed partial class Lowering
{
    // How many ownership scopes enclosed each branch being lowered, beside _generalRcBranches, and
    // whether the branch is one of an `if` that settles the owners its closures take over.
    private readonly List<(int Scopes, bool SettlesMoves)> _branchScopeCounts = [];

    private bool IsOwnerBoundBeforeTheBranch(OwnershipInfo owner)
    {
        if (_branchScopeCounts.Count == 0 || Environment.GetEnvironmentVariable("GRC_NO_CONDITIONALCAPTURERETAINS") is not null)
        {
            return false;
        }

        int index = _ownershipScopes.Count;
        foreach (Dictionary<string, OwnershipInfo> scope in _ownershipScopes)
        {
            index--;
            if (scope.ContainsValue(owner))
            {
                return _branchScopeCounts.Exists(branch => index < branch.Scopes && !branch.SettlesMoves);
            }
        }

        return false;
    }
}
