using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena cell written in what a match takes apart (`match (Error(name), i) with ..`), or in a
// completed task awaited, forked or spawned where it is made (`await fromResult(Error(name))`),
// holds a reference to the loop parameter it is built around. No let owns such a cell and no call's
// frame collects it, so the reference was nobody's: one a round, or one where the loop ends. It goes
// to an owned slot, released at the back edge and at the loop's return like a call's result, with the
// names the match binds, and those bound from them, as the slot's names
// (GRC_NO_MATCHEDCELLPARAMETEROWNER).
public sealed partial class Lowering
{
    private static bool MatchedCellParameterOwnerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_MATCHEDCELLPARAMETEROWNER") is null;

    // The arguments of the constructors in the values being matched or awaited, told by identity.
    private readonly HashSet<Expr> _matchedCellArguments = new(ReferenceEqualityComparer.Instance);

    // The owned slots that keep such an argument's reference, with the argument.
    private readonly List<(object Function, Expr Argument, GeneralRcOwnedSlot Owned)> _matchedCellOwners = [];

    // The argument of the constructor being prepared.
    private Expr? _matchedCellArgument;

    private void NoteMatchedCells(Expr value)
    {
        if (MatchedCellParameterOwnerEnabled && GeneralRcEnabled && _tcoCtx is not null)
        {
            NoteCellsOf(value, insideCell: false);
        }
    }

    private void NoteCellsOf(Expr value, bool insideCell)
    {
        if (insideCell)
        {
            _ = _matchedCellArguments.Add(value);
        }

        switch (value)
        {
            case Expr.TupleLit tuple:
                foreach (Expr element in tuple.Elements)
                {
                    NoteCellsOf(element, insideCell: false);
                }

                return;
            case Expr.If choice:
                NoteCellsOf(choice.Then, insideCell);
                NoteCellsOf(choice.Else, insideCell);
                return;
            case Expr.Await wait:
                NoteCompletedTaskCell(wait.Task);
                return;
        }

        if (TryDescribeConstructorExpression(value, out _, out List<Expr>? arguments, out _) && arguments is not null)
        {
            foreach (Expr argument in arguments)
            {
                NoteCellsOf(argument, insideCell: true);
            }
        }
    }

    // The result cell of a task that is complete where it is made, handed to an operation that reads it
    // once: an await, or a fork, which takes a copy (EmitOwnResultOfCompletedChild).
    private void NoteCompletedTaskCell(Expr task)
    {
        if (MatchedCellParameterOwnerEnabled
            && GeneralRcEnabled
            && DetachedCapturesEnabled
            && _tcoCtx is not null
            && task is Expr.Call call
            && IsFromResultReference(call.Func))
        {
            NoteCellsOf(call.Arg, insideCell: false);
        }
    }

    private bool IsFromResultReference(Expr expression) => expression switch
    {
        Expr.Var name => Lookup(name.Name) is Binding.Intrinsic { Kind: IntrinsicKind.AsyncFromResult },
        Expr.QualifiedVar member => string.Equals(member.Name, "fromResult", StringComparison.Ordinal)
            && string.Equals(ResolveModuleAlias(member.Module), "Ashes.Task", StringComparison.Ordinal),
        _ => false,
    };

    private bool IsMatchedCellArgument(TypeRef type)
        => _matchedCellArgument is { } argument
            && _matchedCellArguments.Contains(argument)
            && !CanArenaReset(Prune(type))
            && !ContainsUnresolvedLayoutType(Prune(type), []);

    // A slot needs the parameter's type to release it. While that is not known (`Error(name)` written
    // before anything says what `name` is), the reference becomes an arena copy once it is.
    private void DeferArenaCopyOfMatchedCellArgument(TypeRef type, int sourceTemp, int retainedTemp)
    {
        if (_tcoCtx is { } loop
            && _matchedCellArgument is { } argument
            && _matchedCellArguments.Contains(argument)
            && ContainsUnresolvedLayoutType(Prune(type), []))
        {
            _pendingArenaParameterCopies.Add(new PendingArenaParameterCopy(loop, retainedTemp, sourceTemp, type));
        }
    }

    private void NoteMatchedCellOwner(GeneralRcOwnedSlot owned)
    {
        if (_matchedCellArgument is { } argument && _matchedCellArguments.Contains(argument))
        {
            _matchedCellOwners.Add((TempNoteScopeKey, argument, owned));
        }
    }

    // A name bound from an expression that holds the cell, or that mentions a name bound from it, may
    // name a part of the slot's value.
    private void NoteMatchedCellBinders(Expr value, IEnumerable<string> names)
    {
        foreach ((object function, Expr argument, GeneralRcOwnedSlot owned) in _matchedCellOwners)
        {
            if (owned.Binders is { } binders
                && ReferenceEquals(function, TempNoteScopeKey)
                && (HoldsExpression(value, argument) || binders.Any(binder => ExprMentionsName(value, binder, 0))))
            {
                binders.UnionWith(names);
            }
        }
    }

    private void NoteMatchedCellBinders(Expr.Match match)
    {
        if (_matchedCellOwners.Count == 0)
        {
            return;
        }

        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (MatchCase matchCase in match.Cases)
        {
            CollectPatternBinders(matchCase.Pattern, names);
        }

        NoteMatchedCellBinders(match.Value, names);
    }

    private static bool HoldsExpression(Expr value, Expr part)
        => ReferenceEquals(value, part) || EnumerateChildren(value).Any(child => HoldsExpression(child, part));
}
