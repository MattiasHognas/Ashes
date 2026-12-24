namespace Ashes.Semantics;

// Only one branch of an `if` and one arm of a `match` runs, so a resource one of them closes or
// moves is still owned where the next one begins: `if c then (join(a) .. join(b)) else (join(b) ..
// join(a))` consumes each handle once whichever branch runs. The branches are lowered one after
// another over the same owners, and the second one saw what the first had done and was refused
// (ASH006, ASH008). What each branch did is undone before the next and put back at the join, where a
// resource any branch released counts as released (GRC_NO_RESOURCEBRANCHES). The closed names
// without an owner go the same way.
public sealed partial class Lowering
{
    private sealed class ResourceBranches(Lowering lowering, List<OwnershipInfo> live)
    {
        private readonly Dictionary<OwnershipInfo, (ResourceReleaseKind Kind, object? CertainIn)> _released = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<(object Function, int Place), ResourceReleaseKind> _releasedUnowned = [];

        private Dictionary<(object Function, int Place), ResourceReleaseKind> _unownedBefore = new(lowering._releasedUnownedResources);

        // At the start of an arm's body, behind its pattern and guard. A guard may fail after it ran
        // and the next arm run then, so what it released stays released for the arms behind it.
        public void BeginArmBody()
        {
            live.RemoveAll(info => info.ReleaseKind != ResourceReleaseKind.None);
            _unownedBefore = new(lowering._releasedUnownedResources);
        }

        // At the end of a branch: its releases are noted and undone for the next one.
        public void EndBranch()
        {
            foreach (OwnershipInfo info in live.Where(info => info.ReleaseKind != ResourceReleaseKind.None))
            {
                (ResourceReleaseKind Kind, object? CertainIn) release = (info.ReleaseKind, info.CertainlyReleasedIn);
                if (!_released.TryAdd(info, release) && _released[info].CertainIn is null)
                {
                    _released[info] = release;
                }

                info.ReleaseKind = ResourceReleaseKind.None;
                info.CertainlyReleasedIn = null;
            }

            foreach (((object, int) place, ResourceReleaseKind releaseKind) in lowering._releasedUnownedResources)
            {
                _releasedUnowned.TryAdd(place, releaseKind);
            }

            lowering._releasedUnownedResources = new(_unownedBefore);
        }

        public void Join()
        {
            EndBranch();
            foreach ((OwnershipInfo info, (ResourceReleaseKind Kind, object? CertainIn) release) in _released)
            {
                info.ReleaseKind = release.Kind;
                info.CertainlyReleasedIn = release.CertainIn;
            }

            lowering._releasedUnownedResources = _releasedUnowned;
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

        return new ResourceBranches(this, live);
    }
}
