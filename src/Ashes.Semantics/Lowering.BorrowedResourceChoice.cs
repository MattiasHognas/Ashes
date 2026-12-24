using Ashes.Frontend;

namespace Ashes.Semantics;

// A choice between resources that stay with their owners: one of them is named again behind the
// binding (`let k = if c then f else g in state(k) + state(f)`), a function captured one, or somebody
// else owns one. The binding is another name for one of them, each owner closes its own at its scope's
// end, and the binding's end closes only what a branch opened itself: a flag, one in front of the
// branches and zero where a named resource is read, tells.
//
// Closing such a binding or handing it on takes the resource from whichever owner it belongs to. The
// owners count as moved from there on, as the one behind `let k = f` does, and at run time each keeps
// its duty to close unless the binding holds its very resource. An owner that shares its resource with
// a function leaves it open then. A function that captured the binding and may outlive it leaves the
// resources open as well, as behind `let k = f` (GRC_NO_CHOICELEAVESNAMEDRESOURCE takes the resource
// although it is named again).
public sealed partial class Lowering
{
    private sealed record BorrowedResourceChoice(List<OwnershipInfo> Owners, int OwnFlagSlot)
    {
        // What functions called by the value reached from outside, or null.
        public ResourceOrigin? Reached { get; init; }

        // Whether the binding stands for a resource of these owners and never for another one.
        public bool AnswersOnlyOwners { get; init; }

        // For owners that may have let go of their resource before the binding, the local with the handle
        // each still held then.
        public Dictionary<OwnershipInfo, int> HandlesWhenBound { get; } = new(ReferenceEqualityComparer.Instance);

        // The parameters it may stand for, with the locals holding their handles.
        public Dictionary<(object Function, int Place), int> Parameters { get; } = [];

        // Closes what a branch opened itself, or null.
        public OwnershipInfo? Own { get; set; }
    }

    // The values of bindings that borrow, and the places of such bindings.
    private readonly Dictionary<Expr, BorrowedResourceChoice> _borrowedResourceChoices = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(object Function, int Place), BorrowedResourceChoice> _borrowedResourceBindings = [];

    // The reads that answer a borrowed choice, and the reads that hand such a binding on as the result
    // of its scope.
    private readonly Dictionary<Expr, BorrowedResourceChoice> _borrowedChoiceReads = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expr> _borrowedChoiceResults = new(ReferenceEqualityComparer.Instance);

    // The places of pattern binders whose resource somebody else owns.
    private readonly HashSet<(object Function, int Place)> _borrowedResourceBinderPlaces = [];

    // The expression each resource's owner is in scope of.
    private readonly Dictionary<OwnershipInfo, Expr> _resourceOwnerScopes = new(ReferenceEqualityComparer.Instance);

    private void BorrowChosenResources(Expr value, List<Expr> reads, List<OwnershipInfo> owners, ResourceOrigin? reached)
    {
        foreach (OwnershipInfo owner in owners.Where(MayTakeResourceFrom))
        {
            owner.OwnedFlagSlot = owner.OwnedFlagSlot >= 0 ? owner.OwnedFlagSlot : NewLocal();
            EmitOwnedFlag(owner, 1);
        }

        BorrowedResourceChoice choice = new(owners, NewLocal())
        {
            Reached = reached,
            AnswersOnlyOwners = AnswersOnlyOwners(value, owners),
        };
        NoteHandlesWhenBound(choice);
        NoteParametersWhenBound(choice, reads);
        EmitFlag(choice.OwnFlagSlot, 1);
        _borrowedResourceChoices[value] = choice;
        foreach (Expr read in reads)
        {
            _borrowedChoiceReads[read] = choice;
        }
    }

    // Whether every result of the value is a resource of one of the owners.
    private bool AnswersOnlyOwners(Expr value, List<OwnershipInfo> owners)
        => value switch
        {
            Expr.Var read => LookupOwnedValue(read.Name) is { } owner && owners.Contains(owner),
            Expr.If conditional => AnswersOnlyOwners(conditional.Then, owners) && AnswersOnlyOwners(conditional.Else, owners),
            Expr.Match match => match.Cases.All(matchCase => AnswersOnlyOwners(matchCase.Body, owners)),
            Expr.Call call => OuterResourcesAnsweredBy(call) is { Made: false, Unnamed: false } reached
                && reached.OuterNames.All(name => LookupOwnedValue(name) is { } owner && owners.Contains(owner)),
            _ => false,
        };

    private bool MayTakeResourceFrom(OwnershipInfo owner)
        => owner is { IsResource: true, IsDropped: false, KeeperName: null, CapturedByClosure: false } && owner.FrameDepth == _lambdaDepth;

    private void NoteReadOfBorrowedChoice(Expr read, string name)
    {
        if (_borrowedChoiceReads.TryGetValue(read, out BorrowedResourceChoice? choice)
            && (LookupOwnedValue(name) is { } owner ? choice.Owners.Contains(owner) : IsBorrowedResourceName(name) || BindingsThatMayHoldParameter(name).Count > 0))
        {
            EmitFlag(choice.OwnFlagSlot, 0);
        }

        if (_borrowedChoiceResults.Contains(read))
        {
            ReleaseOwnersBehindChoice(name);
            _resourcesAnsweredByChoice.UnionWith(OwnersBehindChoice(name));
        }
    }

    // The owners whose resource may have left as the result of an inner scope
    // (`let j = (let k = if c then f else g in k) in state(j) + state(f)`): a read under the first name
    // is no error, as nothing closed the resource.
    private readonly HashSet<OwnershipInfo> _resourcesAnsweredByChoice = new(ReferenceEqualityComparer.Instance);

    private bool MayStillBeRead(OwnershipInfo owner)
        => (owner is { ReleasedOnSomePaths: true, CertainlyReleasedIn: null } && _resourcesAnsweredByChoice.Contains(owner))
            || MayBeUsedBehindClosedChoice(owner);

    // True for a `let` of a value that stays with its owners; the binding gets none.
    private bool BorrowsChosenResource(Expr.Let let, int slot, TypeRef type)
    {
        (object Function, int Place) place = (TempNoteScopeKey, slot);
        _borrowedResourceBindings.Remove(place);
        if (_borrowedResourceChoices.TryGetValue(let.Value, out BorrowedResourceChoice? choice))
        {
            _borrowedResourceBindings[place] = choice;
            EmitOwnsWhatNoFunctionReached(choice, slot, type);
            NoteResultsOfBorrowedChoice(let.Name, let.Body);
            if (MayKeepInFunction(let.Body, let.Name, 0))
            {
                foreach (OwnershipInfo owner in choice.Owners)
                {
                    owner.CapturedByClosure = true;
                }
            }
            else
            {
                TrackOwnedValue($"{let.Name}$own", slot, GetOwnedTypeName(type)!, GetResourceTypeName(type) is not null, null, type);
                choice.Own = LookupOwnedValue($"{let.Name}$own")!;
                choice.Own.OwnedFlagSlot = choice.OwnFlagSlot;
                choice.Own.PutBackRelease(ResourceReleaseKind.Moved, onSomePaths: true);
                NoteOwnerOfParametersOf(choice, choice.Own);
            }

            return true;
        }

        // Another name for a resource somebody else owns.
        if (!ChosenResourceEnabled || let.Value is not Expr.Var renamed || !IsBorrowedResourceName(renamed.Name))
        {
            return false;
        }

        _borrowedResourceBindings[place] = _borrowedResourceBindings.GetValueOrDefault(UnownedResourcePlace(renamed.Name)!.Value)
            ?? new BorrowedResourceChoice([], NewLocal());
        NoteResultsOfBorrowedChoice(let.Name, let.Body);
        return true;
    }

    private void NoteResultsOfBorrowedChoice(string name, Expr scope)
    {
        var results = new List<Expr>();
        CollectResultReads(scope, results);
        _borrowedChoiceResults.UnionWith(results.Where(read => read is Expr.Var variable && string.Equals(variable.Name, name, StringComparison.Ordinal)));
    }

    // Whether a function that may outlive the scope reads the name: any but one bound by a `let` that
    // only calls it.
    private bool MayKeepInFunction(Expr expression, string name, int depth)
    {
        switch (expression)
        {
            case Expr.Lambda lambda:
                return ExprMentionsName(lambda.Body, name, 0);
            case Expr.Let { Value: Expr.Lambda called } let when UsesLetNameOnlyAsDirectCallee(let):
                return MayKeepInFunction(called.Body, name, depth + 1) || MayKeepInFunction(let.Body, name, depth + 1);
        }

        bool keeps = depth > 256;
        if (!keeps)
        {
            _ = MapChildExpressions(expression, child =>
            {
                keeps = keeps || MayKeepInFunction(child, name, depth + 1);
                return child;
            });
        }

        return keeps;
    }

    private bool IsBorrowedResourceName(string name)
        => UnownedResourcePlace(name) is { } place
            && LookupOwnedValue(name) is null
            && (_borrowedResourceBinderPlaces.Contains(place) || _borrowedResourceBindings.ContainsKey(place));

    private BorrowedResourceChoice? BorrowedChoiceBoundTo(string name)
        => UnownedResourcePlace(name) is { } place ? _borrowedResourceBindings.GetValueOrDefault(place) : null;

    // What a binding that borrows may stand for, with what a branch of it opened itself.
    private IEnumerable<OwnershipInfo> OwnersBehindChoice(string name)
        => BorrowedChoiceBoundTo(name) is not { } choice ? BindingsThatMayHoldParameter(name)
            : choice.Own is { } own ? choice.Owners.Append(own)
            : choice.Owners;

    // A binding that owns nothing was closed or handed on.
    private void ReleaseOwnersBehindChoice(string name)
    {
        BorrowedResourceChoice? choice = BorrowedChoiceBoundTo(name);
        IReadOnlyList<OwnershipInfo> owners = choice?.Owners ?? BindingsThatMayHoldParameter(name);
        if (choice is null && owners.Count == 0)
        {
            return;
        }

        NoteLaterRelease(choice?.Own);
        int bindingSlot = HandleSlotOfUnownedName(UnownedResourcePlace(name)!.Value);
        foreach (OwnershipInfo owner in owners)
        {
            if (bindingSlot >= 0 && (MayTakeResourceFrom(owner) || owner is { IsResource: true, ReleasedOnSomePaths: true }))
            {
                EmitOwnerKeepsOtherResource(owner, bindingSlot);
                owner.PutBackRelease(ResourceReleaseKind.Moved, onSomePaths: true);
            }
            else if (!owner.IsDropped)
            {
                owner.ReleaseKind = ResourceReleaseKind.Moved;
            }
        }
    }

    // The owner still has its resource to close when the binding holds another one.
    private void EmitOwnerKeepsOtherResource(OwnershipInfo owner, int bindingSlot)
    {
        int takenTemp = NewTemp();
        Emit(new IrInst.LoadLocal(takenTemp, bindingSlot));
        int ownTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownTemp, owner.Slot));
        int otherTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(otherTemp, takenTemp, ownTemp));
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, owner.OwnedFlagSlot));
        int stillOwnedTemp = NewTemp();
        Emit(new IrInst.AndInt(stillOwnedTemp, ownedTemp, otherTemp));
        Emit(new IrInst.StoreLocal(owner.OwnedFlagSlot, stillOwnedTemp));
    }

    private bool NotesBorrowedResourceBinder(string name, bool borrowed)
    {
        if (UnownedResourcePlace(name) is { } place)
        {
            _ = borrowed ? _borrowedResourceBinderPlaces.Add(place) : _borrowedResourceBinderPlaces.Remove(place);
        }

        return borrowed;
    }

    // Whether the choice leaves its resources with their owners because one of them is named again. A
    // value holding a resource may be used again wherever it went, so it stays only when the binding is
    // read and nothing else.
    private bool IsNamedAgainBehindChoice(Expr.Let let, List<Expr> reads, List<OwnershipInfo> owners)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CHOICELEAVESNAMEDRESOURCE") is not null
            || (owners.Find(owner => !owner.IsResource) is { Type: { } type } && !OnlyReadsResourcesInside(let.Body, let.Name, type, 0)))
        {
            return false;
        }

        foreach (string name in reads.Select(read => read is Expr.QualifiedVar field ? field.Module : ((Expr.Var)read).Name).Distinct(StringComparer.Ordinal))
        {
            if (LookupOwnedValue(name) is not { } owner || !owners.Contains(owner))
            {
                continue;
            }

            string resolved = ResolveOwnershipAlias(name);
            List<string> names = [resolved, .. _ownershipAliases.Keys.Where(alias => string.Equals(ResolveOwnershipAlias(alias), resolved, StringComparison.Ordinal))];
            Expr scope = _resourceOwnerScopes.GetValueOrDefault(owner) ?? let.Body;
            if (MentionsBehind(scope, let.Value, names, 0) ?? (MentionCount(scope, names) > MentionCount(let.Value, names)))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a name occurs in the scope where it may run behind the value; null when the value is not
    // found there.
    private static bool? MentionsBehind(Expr scope, Expr value, List<string> names, int depth)
    {
        if (ReferenceEquals(scope, value))
        {
            return false;
        }

        if (depth > 256)
        {
            return null;
        }

        var children = new List<Expr>();
        _ = MapChildExpressions(scope, child =>
        {
            children.Add(child);
            return child;
        });
        for (int index = 0; index < children.Count; index++)
        {
            if (MentionsBehind(children[index], value, names, depth + 1) is not { } inside)
            {
                continue;
            }

            Expr holder = children[index];
            IEnumerable<Expr> behind = scope switch
            {
                Expr.Let let => ReferenceEquals(holder, let.Value) ? [let.Body] : [],
                Expr.LetResult let => ReferenceEquals(holder, let.Value) ? [let.Body] : [],
                Expr.LetRecursive let => ReferenceEquals(holder, let.Value) ? [let.Body] : [],
                Expr.If conditional => ReferenceEquals(holder, conditional.Cond) ? [conditional.Then, conditional.Else] : [],
                Expr.Match match when !ReferenceEquals(holder, match.Value) && !match.Cases.Any(matchCase => ReferenceEquals(holder, matchCase.Guard)) => [],
                _ => children.Where(child => !ReferenceEquals(child, holder)),
            };
            return inside || behind.Any(part => MentionCount(part, names) > 0);
        }

        return null;
    }

    private static int MentionCount(Expr expression, List<string> names)
        => names.Sum(name => CountNameOccurrences(expression, name) + CountFieldReads(expression, name));

    // Whether every use of the name takes the resources out to read them.
    private bool OnlyReadsResourcesInside(Expr expression, string name, TypeRef type, int depth)
    {
        if (!ExprMentionsName(expression, name, 0))
        {
            return true;
        }

        switch (expression)
        {
            case Expr.Var or Expr.Lambda:
                return false;
            case Expr.Match { Value: Expr.Var scrutinee } match when string.Equals(scrutinee.Name, name, StringComparison.Ordinal):
                return ArmsOnlyReadResources(match, name, type);
            case Expr.Call { Arg: Expr.Var argument } call when string.Equals(argument.Name, name, StringComparison.Ordinal):
                var arguments = new List<Expr>();
                Expr root = CollectCallArgs(call, arguments);
                return CalleeOnlyReadsResourcesInside(root, arguments.Count - 1) && !ExprMentionsName(call.Func, name, 0);
        }

        bool reads = depth <= 256;
        if (reads)
        {
            _ = MapChildExpressions(expression, child =>
            {
                reads = reads && OnlyReadsResourcesInside(child, name, type, depth + 1);
                return child;
            });
        }

        return reads;
    }

    private bool ArmsOnlyReadResources(Expr.Match match, string name, TypeRef type)
    {
        bool saved = _borrowReadThroughProvenCallees;
        _borrowReadThroughProvenCallees = true;
        try
        {
            return match.Cases.All(matchCase => ArmOnlyReadsItsResources(matchCase, name, type) == true);
        }
        finally
        {
            _borrowReadThroughProvenCallees = saved;
        }
    }

    // A match over a binding that owns nothing: no arm closes what it takes out by itself, and an arm
    // that may do more than read it takes it from the owners.
    private bool ArmsCloseNothingOfBorrowedChoice(Expr.Match match, string scrutinee, TypeRef valueType)
    {
        if (!ChosenResourceEnabled || !IsBorrowedResourceName(scrutinee))
        {
            return false;
        }

        if (!ArmsOnlyReadResources(match, scrutinee, valueType))
        {
            ReleaseOwnersBehindChoice(scrutinee);
        }

        return true;
    }
}
