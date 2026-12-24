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
// Where one of them is named again behind the binding, was captured by a function, or is only borrowed
// here, a binding takes nothing (Lowering.BorrowedResourceChoice.cs). A choice stored or handed on
// leaves such resources open, as nobody knows how long the taker holds them (GRC_NO_CHOSENRESOURCE).
public sealed partial class Lowering
{
    private static bool ChosenResourceEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHOSENRESOURCE") is null;

    // The reads a choice takes its resource from, each moving the owner where it is lowered.
    private readonly HashSet<Expr> _chosenResourceReads = new(ReferenceEqualityComparer.Instance);

    private int _resourceChoiceLetCount;

    // Called in front of the lowering of a binding's value.
    private void BindChosenResources(Expr.Let let)
    {
        NoteBoundLiteral(let);
        if (ResourcesChosenBy(let.Value) is not { } choice)
        {
            return;
        }

        if (choice.TakesThem && !IsNamedAgainBehindChoice(let, choice.Reads, choice.Owners))
        {
            _chosenResourceReads.UnionWith(choice.Reads);
            return;
        }

        ReportReadsOfReleasedResources(choice.Reads, choice.Owners);
        BorrowChosenResources(let.Value, choice.Reads, choice.Owners, choice.Reached);
    }

    // Called in front of the lowering of a value that something takes over for good.
    // The taker certainly closes it when it is an aggregate or a close, and may not when it is a call.
    private void HandOverChosenResource(Expr value, bool certainly = true)
    {
        if (ResourcesChosenBy(value) is not { } choice)
        {
            return;
        }

        // A call that answers one resource and no other takes that one.
        bool takesOne = certainly
            && SecondStoreEnabled
            && choice is { Reached: { Made: false, Unnamed: false, OuterNames.Count: 1 }, Owners.Count: 1 };
        if (takesOne && CertainReleaseOf(choice.Owners[0]) is { } released)
        {
            ReportReleasedResource(GetSpan(value), choice.Reached!.OuterNames.First(), released);
        }

        if (choice.TakesThem)
        {
            _chosenResourceReads.UnionWith(choice.Reads);
            return;
        }

        ReportReadsOfReleasedResources(choice.Reads, choice.Owners);
        foreach (OwnershipInfo owner in choice.Owners)
        {
            owner.ReleaseKind = owner.IsDropped ? owner.ReleaseKind : ResourceReleaseKind.Moved;
            if (takesOne)
            {
                owner.CertainlyReleasedIn = TempNoteScopeKey;
                owner.ReleasedPerhaps = false;
                owner.ReleasedThroughChoice = false;
            }
        }
    }

    // A name that certainly gave its resource away is not a choice any more.
    private void ReportReadsOfReleasedResources(List<Expr> reads, List<OwnershipInfo> owners)
    {
        foreach (Expr.Var read in reads.OfType<Expr.Var>())
        {
            if (LookupOwnedValue(read.Name) is { IsResource: true, IsDropped: true } released
                && owners.Contains(released)
                && !MayBeUsedBehindClosedChoice(released)
                && ReferenceEquals(released.CertainlyReleasedIn, TempNoteScopeKey))
            {
                ReportResourceUseAfterRelease(GetSpan(read), read.Name, released);
            }
        }
    }

    private T StoringChosenResources<T>(T aggregate, IReadOnlyList<Expr> parts, bool certainly = true)
    {
        foreach (Expr part in parts)
        {
            HandOverChosenResource(part, certainly);
        }

        return aggregate;
    }

    private Expr.ListLit StoringListedChoices(Expr.ListLit list)
        => _readResourceLists.Contains(list) ? list : StoringChosenResources(list, list.Elements);

    private void HandOverChoiceToConsumingCallee(Expr rootExpr, List<Expr> arguments, int argumentIndex)
    {
        if (!CalleeParamBorrowsOnly(rootExpr, argumentIndex) && !CalleeOnlyReadsResourcesInside(rootExpr, argumentIndex))
        {
            HandOverChosenResource(arguments[argumentIndex], certainly: PassesResourceToClosingParameter(rootExpr, arguments, argumentIndex));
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
    {
        NoteChosenParameters(let);
        return ResourceKeeperEnabled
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
    }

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

    private (List<Expr> Reads, List<OwnershipInfo> Owners, bool TakesThem, ResourceOrigin? Reached)? ResourcesChosenBy(Expr value)
    {
        if (_collectInferredTraitElaboration
            || !ChosenResourceEnabled
            || value is not (Expr.If or Expr.Match or Expr.Let or Expr.LetRecursive or Expr.Call))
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
            if (LookupOwnedValue(name) is { } owner)
            {
                owners.Add(owner);
                takesThem &= owner is { KeeperName: null, CapturedByClosure: false, IsDropped: false } && owner.FrameDepth == _lambdaDepth;
            }
            else
            {
                owners.AddRange(OwnersBehindChoice(name));
                takesThem &= binding is Binding.Local or Binding.Scheme && !IsBorrowedResourceName(name) && BindingsThatMayHoldParameter(name).Count == 0;
            }
        }

        foreach (OwnershipInfo record in reads.OfType<Expr.QualifiedVar>().Select(OwnerOfResourceField).OfType<OwnershipInfo>())
        {
            found = true;
            owners.Add(record);
            takesThem &= record is { CapturedByClosure: false, IsDropped: false } && record.FrameDepth == _lambdaDepth;
        }

        // A resource a called function answers from outside itself stays where it is.
        ResourceOrigin? reached = OuterResourcesAnsweredBy(value);
        if (reached is not null)
        {
            found = true;
            takesThem = false;
            owners.AddRange(reached.OuterNames
                .SelectMany(name => LookupOwnedValue(name) is { } owner ? [owner] : OwnersBehindChoice(name))
                .Where(owner => !owners.Contains(owner)));
        }

        return found ? (reads, owners, takesThem, reached) : null;
    }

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
}
