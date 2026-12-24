using Ashes.Frontend;

namespace Ashes.Semantics;

// One of several resources, chosen by a branch: `let k = if c then f else g in ..`, the same written
// as a `match`, nested, or with a branch that opens a resource itself. The binding owned what it was
// given and closed it, and so did the owner of `f` or `g`: the number was closed twice, the second
// time perhaps for the next file opened. The chosen one belongs to the new binding from there on; its
// own binding is moved in the branch that reads it, so the flag of the branches tells its scope's end
// which of them is still to be closed. A choice stored into an aggregate, closed, or passed to a
// function that consumes it moves the same way, and a choice matched where it is made is bound first.
//
// A resource a function captured, or one this function only borrows, is not the choice's to take:
// then nothing moves, the binding owns nothing, and a branch that opened one itself leaves it open.
// Closing or handing on such a binding releases every resource it may stand for, as nobody knows
// which one it was (GRC_NO_CHOSENRESOURCE).
public sealed partial class Lowering
{
    private static bool ChosenResourceEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHOSENRESOURCE") is null;

    // The reads a choice takes its resource from, each moving the owner where it is lowered.
    private readonly HashSet<Expr> _chosenResourceReads = new(ReferenceEqualityComparer.Instance);

    // The values of bindings that own nothing, with the owners they may stand for.
    private readonly Dictionary<Expr, List<OwnershipInfo>> _borrowedResourceChoices = new(ReferenceEqualityComparer.Instance);

    // The same owners by the place of the binding.
    private readonly Dictionary<(object Function, int Place), List<OwnershipInfo>> _borrowedResourceBindings = [];

    // The places of pattern binders whose resource somebody else owns.
    private readonly HashSet<(object Function, int Place)> _borrowedResourceBinderPlaces = [];

    private int _resourceChoiceLetCount;

    // Called in front of the lowering of a value that something takes over.
    private void TakeChosenResources(Expr value)
    {
        if (ResourcesChosenBy(value) is not { } choice)
        {
            return;
        }

        if (choice.TakesThem)
        {
            _chosenResourceReads.UnionWith(choice.Reads);
        }
        else
        {
            // A name that certainly gave its resource away is not a choice any more.
            foreach (Expr.Var read in choice.Reads.OfType<Expr.Var>())
            {
                if (LookupOwnedValue(read.Name) is { IsResource: true, IsDropped: true } released
                    && choice.Owners.Contains(released)
                    && ReferenceEquals(released.CertainlyReleasedIn, TempNoteScopeKey))
                {
                    ReportResourceUseAfterRelease(GetSpan(read), read.Name, released);
                }
            }

            _borrowedResourceChoices[value] = choice.Owners;
        }
    }

    // The same for a value that leaves the binding's scope for good: what the choice may not take stays
    // open, as nobody knows how long the taker holds it.
    private void HandOverChosenResource(Expr value)
    {
        TakeChosenResources(value);
        if (_borrowedResourceChoices.TryGetValue(value, out List<OwnershipInfo>? owners))
        {
            LeaveOpen(owners);
        }
    }

    private T StoringChosenResources<T>(T aggregate, IReadOnlyList<Expr> parts)
    {
        foreach (Expr part in parts)
        {
            HandOverChosenResource(part);
        }

        return aggregate;
    }

    private Expr.ListLit StoringListedChoices(Expr.ListLit list)
        => _readResourceLists.Contains(list) ? list : StoringChosenResources(list, list.Elements);

    private void HandOverChoiceToConsumingCallee(Expr rootExpr, Expr argument, int argumentIndex)
    {
        if (!CalleeParamBorrowsOnly(rootExpr, argumentIndex) && !CalleeOnlyReadsResourcesInside(rootExpr, argumentIndex))
        {
            HandOverChosenResource(argument);
        }
    }

    private void MoveChosenResource(Expr read)
    {
        if (read is Expr.Var variable && LookupOwnedValue(variable.Name) is { IsResource: true })
        {
            NoteCertainRelease(variable.Name, ResourceReleaseKind.Moved);
        }

        MarkResourceArgMoved(read);
    }

    // The body of a `let` that took one of several resources, with a keeper beside the binding when a
    // function of the body reads it, as a match arm binds one.
    private Expr BodyKeepingChosenResource(Expr.Let let)
        => ResourceKeeperEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && LookupOwnedValue(let.Name) is { IsResource: true, IsDropped: false, KeeperName: null }
            && ResourcesChosenIn(let.Value)
            && SomeLambdaMentions(let.Body, let.Name, 0)
                ? new Expr.Let(
                    ResourceKeeperName(let.Name),
                    new Expr.Call(new Expr.Var(ResourceKeeperIntrinsic), new Expr.Var(let.Name)),
                    HoldKeeperInLambdas(let.Body, let.Name))
                : let.Body;

    private bool ResourcesChosenIn(Expr value)
    {
        var reads = new List<Expr>();
        CollectResultReads(value, reads);
        return value is not (Expr.Var or Expr.QualifiedVar) && reads.Exists(_chosenResourceReads.Contains);
    }

    // A match over such a value, with the value bound first: the rules for a named value apply.
    private Expr.Let? ResourceChoiceLet(Expr.Match match)
    {
        if (ResourcesChosenBy(match.Value) is null)
        {
            return null;
        }

        string name = $"__resource_choice_{_resourceChoiceLetCount++}";
        Expr.Var scrutinee = new(name);
        AstSpans.Set(scrutinee, AstSpans.GetOrDefault(match.Value));
        Expr.Match named = match with { Value = scrutinee };
        AstSpans.Set(named, AstSpans.GetOrDefault(match));
        Expr.Let bound = new(name, match.Value, named);
        AstSpans.Set(bound, AstSpans.GetOrDefault(match));
        return bound;
    }

    private (List<Expr> Reads, List<OwnershipInfo> Owners, bool TakesThem)? ResourcesChosenBy(Expr value)
    {
        if (_collectInferredTraitElaboration
            || !ChosenResourceEnabled
            || value is not (Expr.If or Expr.Match or Expr.Let or Expr.LetRecursive))
        {
            return null;
        }

        var reads = new List<Expr>();
        CollectResultReads(value, reads);
        HashSet<string> outer = reads.Count == 0 ? [] : FreeVars(value, []);
        var owners = new List<OwnershipInfo>();
        bool takesThem = true;
        bool found = false;
        foreach (string name in reads.OfType<Expr.Var>().Select(read => read.Name).Distinct(StringComparer.Ordinal).Where(outer.Contains))
        {
            if (Lookup(name) is not { } binding || !TypeHoldsResource(binding.Type, 0))
            {
                continue;
            }

            found = true;
            OwnershipInfo? owner = LookupOwnedValue(name);
            if (owner is not null)
            {
                owners.Add(owner);
            }

            takesThem &= owner is null
                ? binding is Binding.Local or Binding.Scheme && !IsBorrowedResourceName(name)
                : owner is { KeeperName: null, CapturedByClosure: false, IsDropped: false } && owner.FrameDepth == _lambdaDepth;
        }

        foreach (OwnershipInfo record in reads.OfType<Expr.QualifiedVar>().Select(OwnerOfResourceField).OfType<OwnershipInfo>())
        {
            found = true;
            owners.Add(record);
            takesThem &= record is { CapturedByClosure: false, IsDropped: false } && record.FrameDepth == _lambdaDepth;
        }

        return found ? (reads, owners, takesThem) : null;
    }

    private bool IsBorrowedResourceName(string name)
        => UnownedResourcePlace(name) is { } place
            && (_borrowedResourceBinderPlaces.Contains(place) || _borrowedResourceBindings.ContainsKey(place));

    // The names whose value may be the result of the expression.
    private static void CollectResultReads(Expr expression, List<Expr> reads)
    {
        switch (expression)
        {
            case Expr.Var or Expr.QualifiedVar:
                reads.Add(expression);
                break;
            case Expr.Let let:
                CollectResultReads(let.Body, reads);
                break;
            case Expr.LetRecursive let:
                CollectResultReads(let.Body, reads);
                break;
            case Expr.If conditional:
                CollectResultReads(conditional.Then, reads);
                CollectResultReads(conditional.Else, reads);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectResultReads(matchCase.Body, reads);
                }

                break;
        }
    }

    // True for a `let` of a value that stays with its owners; the binding gets none.
    private bool BorrowsChosenResource(Expr.Let let, int slot)
    {
        if (!_borrowedResourceChoices.TryGetValue(let.Value, out List<OwnershipInfo>? owners))
        {
            // Another name for a resource somebody else owns.
            if (!ChosenResourceEnabled
                || let.Value is not Expr.Var renamed
                || UnownedResourcePlace(renamed.Name) is not { } place
                || !(_borrowedResourceBindings.TryGetValue(place, out owners) || _borrowedResourceBinderPlaces.Contains(place)))
            {
                return false;
            }
        }

        _borrowedResourceBindings[(TempNoteScopeKey, slot)] = owners ?? [];
        return true;
    }

    // A binding that owns nothing was closed or handed on: none of the resources it may stand for is
    // closed again.
    private void ReleaseOwnersBehindChoice(string name)
    {
        if (UnownedResourcePlace(name) is { } place && _borrowedResourceBindings.TryGetValue(place, out List<OwnershipInfo>? owners))
        {
            LeaveOpen(owners);
        }
    }

    private static void LeaveOpen(List<OwnershipInfo> owners)
    {
        foreach (OwnershipInfo owner in owners.Where(owner => !owner.IsDropped))
        {
            owner.ReleaseKind = ResourceReleaseKind.Moved;
        }
    }

    private bool NotesBorrowedResourceBinder(string name, bool borrowed)
    {
        if (UnownedResourcePlace(name) is { } place)
        {
            _ = borrowed ? _borrowedResourceBinderPlaces.Add(place) : _borrowedResourceBinderPlaces.Remove(place);
        }

        return borrowed;
    }
}
