namespace Ashes.Semantics;

// A counted closure made in one branch over an owner bound before the branch (`let names = churn(5)
// ([]) in if v == 0 then Act(given (x) -> x + size(names)) else Num(size(names))`) took the owner over
// without a retain, which marks the owner as gone for the whole function: no other branch released
// it, nor retained it for a cell of its own. Such a closure takes a reference of its own, and the
// owner stays with its scope, which releases it on every path (GRC_NO_CONDITIONALCAPTURERETAINS).
public sealed partial class Lowering
{
    // How many ownership scopes enclosed each branch being lowered, beside _generalRcBranches.
    private readonly List<int> _branchScopeCounts = [];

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
                return index < _branchScopeCounts[^1];
            }
        }

        return false;
    }
}
