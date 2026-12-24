namespace Ashes.Semantics;

// Only one branch of an `if` and one arm of a `match` runs, so a resource one of them closes or
// moves is still owned where the next one begins: `if c then (join(a) .. join(b)) else (join(b) ..
// join(a))` consumes each handle once whichever branch runs. The branches are lowered one after
// another over the same owners, and the second one saw what the first had done and was refused
// (ASH006, ASH008). What each branch did is undone before the next and put back at the join, where a
// resource any branch released counts as released (GRC_NO_RESOURCEBRANCHES).
public sealed partial class Lowering
{
    private sealed class ResourceBranches(List<OwnershipInfo> live)
    {
        private readonly Dictionary<OwnershipInfo, ResourceReleaseKind> _released = new(ReferenceEqualityComparer.Instance);

        // At the start of an arm's body, behind its pattern and guard. A guard may fail after it ran
        // and the next arm run then, so what it released stays released for the arms behind it.
        public void BeginArmBody() => live.RemoveAll(info => info.ReleaseKind != ResourceReleaseKind.None);

        // At the end of a branch: its releases are noted and undone for the next one.
        public void EndBranch()
        {
            foreach (OwnershipInfo info in live.Where(info => info.ReleaseKind != ResourceReleaseKind.None))
            {
                _released.TryAdd(info, info.ReleaseKind);
                info.ReleaseKind = ResourceReleaseKind.None;
            }
        }

        public void Join()
        {
            EndBranch();
            foreach ((OwnershipInfo info, ResourceReleaseKind releaseKind) in _released)
            {
                info.ReleaseKind = releaseKind;
            }
        }

        public T EndBranchBefore<T>(Func<T> next)
        {
            EndBranch();
            return next();
        }

        public void JoinBefore(Action next)
        {
            Join();
            next();
        }
    }

    // The arms being lowered, innermost last.
    private readonly Stack<ResourceBranches> _matchArmResources = new();

    private ResourceBranches BeginResourceBranches()
    {
        List<OwnershipInfo> live = [];
        if (Environment.GetEnvironmentVariable("GRC_NO_RESOURCEBRANCHES") is null)
        {
            foreach (Dictionary<string, OwnershipInfo> scope in _ownershipScopes)
            {
                live.AddRange(scope.Values.Where(info => info.ReleaseKind == ResourceReleaseKind.None && (info.IsResource || info.IsResourceBearing)));
            }
        }

        return new ResourceBranches(live);
    }
}
