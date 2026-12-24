using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// Only one branch of an `if` and one arm of a `match` runs, so a resource one of them closes or
// moves is still owned where the next one begins: `if c then (join(a) .. join(b)) else (join(b) ..
// join(a))` consumes each handle once whichever branch runs. The branches are lowered one after
// another over the same owners, and the second one saw what the first had done and was refused
// (ASH006, ASH008). What each branch did is undone before the next and put back at the join, where a
// resource any branch released counts as released (GRC_NO_RESOURCEBRANCHES). The closed names
// without an owner go the same way.
//
// A resource only some branches released is still open behind the others. Which one ran is kept in a
// flag: one before the branches, zero at the end of each branch that released it. The scope's end, a
// loop's back edge and an exit close the resource when the flag is still one. A later release of a
// value some branch released (which is no error for a value holding a resource) clears the flag
// where it happens (GRC_NO_RESOURCEBRANCHFLAG). A kept resource needs none: its keeper is disarmed on
// the paths that release it.
public sealed partial class Lowering
{
    private sealed class ResourceBranches(Lowering lowering, List<OwnershipInfo> live)
    {
        private readonly record struct Release(ResourceReleaseKind Kind, object? CertainIn);

        private readonly Dictionary<OwnershipInfo, Release> _released = new(ReferenceEqualityComparer.Instance);

        // How many branches released the owner on every path through them.
        private readonly Dictionary<OwnershipInfo, int> _wholeReleases = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<(object Function, int Place), ResourceReleaseKind> _releasedUnowned = [];

        // The owners a branch may have released without that being certain on it.
        private readonly HashSet<OwnershipInfo> _releasedPerhaps = new(ReferenceEqualityComparer.Instance);

        // How many branches ended with the name released.
        private readonly Dictionary<(object Function, int Place), int> _unownedReleases = [];

        private Dictionary<(object Function, int Place), ResourceReleaseKind> _unownedBefore = new(lowering._releasedUnownedResources);

        // Owners that a chosen binding may have released in front of the branches. Their flag holds
        // whatever a branch does; what is known of them is the same for each branch.
        private readonly List<(OwnershipInfo Owner, Release Release)> _releasedThroughChoice =
            OwnersReleasedThroughChoice(lowering);

        private readonly ImmutableDictionary<(object Function, int Place), ImmutableList<OwnershipInfo>> _parameterOwnersBefore =
            lowering._ownersOfChosenParameters;

        // Those of the owners released by a branch other than through such a binding.
        private readonly HashSet<OwnershipInfo> _releasedOutright = new(ReferenceEqualityComparer.Instance);

        private int _branches;

        // Every branch construct walks all the owners in scope, and hardly any was released this way.
        private static List<(OwnershipInfo Owner, Release Release)> OwnersReleasedThroughChoice(Lowering lowering)
        {
            List<(OwnershipInfo Owner, Release Release)> known = [];
            foreach (Dictionary<string, OwnershipInfo> scope in lowering._ownershipScopes)
            {
                foreach (OwnershipInfo owner in scope.Values)
                {
                    if (owner.ReleasedThroughChoice
                        && lowering.MayBeUsedBehindClosedChoice(owner)
                        && !known.Exists(other => ReferenceEquals(other.Owner, owner)))
                    {
                        known.Add((owner, new Release(owner.ReleaseKind, owner.CertainlyReleasedIn)));
                    }
                }
            }

            return known;
        }

        // At the start of an arm's body, behind its pattern and guard. A guard may fail after it ran
        // and the next arm run then, so what it released stays released for the arms behind it.
        public void BeginArmBody()
        {
            live.RemoveAll(info => info.ReleaseKind != ResourceReleaseKind.None);
            _releasedThroughChoice.RemoveAll(known => !known.Owner.ReleasedThroughChoice);
            _unownedBefore = new(lowering._releasedUnownedResources);
        }

        // In front of the jump that ends a branch.
        public void EmitReleases()
        {
            _branches++;
            foreach (OwnershipInfo info in live.Where(info => info.IsDropped && !info.ReleasedOnSomePaths))
            {
                _wholeReleases[info] = _wholeReleases.GetValueOrDefault(info) + 1;
                if (info.OwnedFlagSlot >= 0)
                {
                    lowering.EmitOwnedFlag(info, 0);
                }
            }
        }

        // At the end of a branch: its releases are noted and undone for the next one.
        public void EndBranch()
        {
            foreach (OwnershipInfo info in live.Where(info => info.IsDropped))
            {
                Release release = new(info.ReleaseKind, info.CertainlyReleasedIn);
                if (!_released.TryAdd(info, release) && _released[info].CertainIn is null)
                {
                    _released[info] = release;
                }

                info.ReleasedUnproven |= info.CertainlyReleasedIn is null;
                if (info.ReleasedPerhaps || info.ReleasedUnproven)
                {
                    _releasedPerhaps.Add(info);
                }

                if (!info.ReleasedThroughChoice)
                {
                    _releasedOutright.Add(info);
                }

                info.ReleaseKind = ResourceReleaseKind.None;
                info.CertainlyReleasedIn = null;
                info.ReleasedPerhaps = false;
                info.ReleasedThroughChoice = false;
            }

            foreach ((OwnershipInfo owner, Release release) in _releasedThroughChoice)
            {
                if (!owner.ReleasedThroughChoice)
                {
                    _releasedOutright.Add(owner);
                }

                PutBack(owner, release);
                owner.ReleasedThroughChoice = true;
            }

            foreach (((object, int) place, ResourceReleaseKind releaseKind) in lowering._releasedUnownedResources)
            {
                _releasedUnowned.TryAdd(place, releaseKind);
                _unownedReleases[place] = _unownedReleases.GetValueOrDefault(place) + 1;
            }

            lowering._releasedUnownedResources = new(_unownedBefore);
            lowering._ownersOfChosenParameters = _parameterOwnersBefore;
        }

        private static void PutBack(OwnershipInfo owner, Release release)
        {
            owner.PutBackRelease(release.Kind, onSomePaths: true);
            owner.CertainlyReleasedIn = release.CertainIn;
            owner.ReleasedPerhaps = true;
        }

        public void Join()
        {
            EndBranch();
            foreach ((OwnershipInfo info, Release release) in _released)
            {
                bool onSomePaths = info.OwnedFlagSlot >= 0 && _wholeReleases.GetValueOrDefault(info) < _branches;
                info.PutBackRelease(release.Kind, onSomePaths);
                info.CertainlyReleasedIn = release.CertainIn;
                info.ReleasedPerhaps = _releasedPerhaps.Contains(info) || _wholeReleases.GetValueOrDefault(info) < _branches;
                info.ReleasedThroughChoice = info.ReleasedOnSomePaths && !_releasedOutright.Contains(info);
            }

            foreach ((OwnershipInfo owner, _) in _releasedThroughChoice)
            {
                owner.ReleasedThroughChoice = !_releasedOutright.Contains(owner);
            }

            lowering._releasedUnownedResources = _releasedUnowned;
            lowering._perhapsReleasedUnownedResources.UnionWith(
                _releasedUnowned.Keys.Where(place => _unownedReleases.GetValueOrDefault(place) < _branches));
        }

        public T EndBranchBefore<T>(Func<T> next)
        {
            EndBranch();
            return next();
        }

        // At the end of the last branch, which falls into the join.
        public void JoinBefore(Action next)
        {
            EmitReleases();
            Join();
            next();
        }
    }

    // The arms being lowered, innermost last.
    private readonly Stack<ResourceBranches> _matchArmResources = new();

    // Called in front of the first branch's code, where every path to a branch passes.
    private ResourceBranches BeginResourceBranches(Expr construct)
    {
        List<OwnershipInfo> live = [];
        if (Environment.GetEnvironmentVariable("GRC_NO_RESOURCEBRANCHES") is null)
        {
            foreach (Dictionary<string, OwnershipInfo> scope in _ownershipScopes)
            {
                foreach (OwnershipInfo info in scope.Values)
                {
                    if ((info.IsResource || info.IsResourceBearing) && info.ReleaseKind == ResourceReleaseKind.None)
                    {
                        live.Add(info);
                    }
                }
            }
        }

        if (live.Count > 0 && !_collectInferredTraitElaboration && Environment.GetEnvironmentVariable("GRC_NO_RESOURCEBRANCHFLAG") is null)
        {
            HashSet<OwnershipInfo> mentioned = new(ReferenceEqualityComparer.Instance);
            mentioned.UnionWith(FreeVars(construct, []).Select(LookupOwnedValue).OfType<OwnershipInfo>());
            foreach (OwnershipInfo info in live.Where(info => mentioned.Contains(info) && info.FrameDepth == _lambdaDepth && info.KeeperName is null))
            {
                info.OwnedFlagSlot = info.OwnedFlagSlot >= 0 ? info.OwnedFlagSlot : NewLocal();
                EmitOwnedFlag(info, 1);
            }
        }

        return new ResourceBranches(this, live);
    }

    private ResourceBranches EmitBranchChoice(Expr.If conditional, int conditionTemp, string elseLabel)
    {
        ResourceBranches branches = BeginResourceBranches(conditional);
        Emit(new IrInst.JumpIfFalse(conditionTemp, elseLabel));
        return branches;
    }

    private void EmitOwnedFlag(OwnershipInfo info, int owned) => EmitFlag(info.OwnedFlagSlot, owned);

    private void EmitFlag(int slot, int value)
    {
        int flagTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(flagTemp, value));
        Emit(new IrInst.StoreLocal(slot, flagTemp));
    }

    // A release of a value that earlier branches released on some paths only: nothing is left to
    // close behind this point.
    private void NoteLaterRelease(OwnershipInfo? info)
    {
        if (info is { ReleasedOnSomePaths: true } && info.FrameDepth == _lambdaDepth)
        {
            EmitOwnedFlag(info, 0);
            info.ReleasedThroughChoice = false;
        }
    }

    // Closes a resource some paths released, on the others. One a closure captured stays open, as at
    // any scope end.
    private void EmitDropWhereStillOwned(OwnershipInfo info)
    {
        if (!info.ReleasedOnSomePaths || info.CapturedByClosure || info.FrameDepth != _lambdaDepth)
        {
            return;
        }

        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, info.OwnedFlagSlot));
        string releasedLabel = NewLabel("resource_released");
        Emit(new IrInst.JumpIfFalse(ownedTemp, releasedLabel));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, info.Slot));
        if (info.IsResource)
        {
            EmitResourceCleanup(valueTemp, info.TypeName);
        }
        else if (info.Type is not null)
        {
            EmitResourceBearingDrop(valueTemp, info.Type);
            Emit(new IrInst.RcDrop(valueTemp, info.TypeName, -1, info.RuntimeManaged));
        }

        Emit(new IrInst.Label(releasedLabel));
    }
}
