using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A tuple beside a part whose type the loop never learns replaces a loop parameter
/// (<c>| (r, _) -> let w = (r, cells(2)([])) in loop(i + 1)(w)</c>). It stays in the arena, and a
/// fresh counted part of a type with no complete arena copy is kept there by the reference it came
/// with, which nothing released: one value for every turn. The part gets an owned slot, and the
/// value the earlier turn's tuple held is released at the back edge as the field of a replaced cell
/// is. The tuple's other parts do not hold it: a name matched out of one of them (<c>r</c>) is not
/// taken for a name of the part, as long as the tuple is handed on as it is
/// (<c>GRC_NO_REPLACEDTUPLEELEMENT</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ReplacedTupleElementEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_REPLACEDTUPLEELEMENT") is null;

    private ReplacedCellEntry? ReplacedTupleEntryOf(Expr.TupleLit? tuple, int element)
    {
        if (tuple is null
            || !ReplacedTupleElementEnabled
            || !ReplacedCellFreshFieldEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _tcoCtx is not { TmcShapePresent: false, Body: not null } tco)
        {
            return null;
        }

        if (_loopCellLet is { Value: Expr.TupleLit written } let && PathToElement(written, tuple, element) is { } path)
        {
            return new ReplacedCellEntry(tco, let.Name, -1, written, path);
        }

        if (!_loweringTcoBackEdgeArguments
            || _tcoArgumentDestination is not { } destination
            || !ReferenceEquals(destination.Loop, tco)
            || tco.ParamSlots.IndexOf(destination.Slot) is not (>= 0 and int position))
        {
            return null;
        }

        return _tcoArgumentExpression is { } argument
            && StripOrSelf(argument) is Expr.TupleLit successor
            && PathToElement(successor, tuple, element) is { } inSuccessor
            ? new ReplacedCellEntry(tco, null, position, successor, inSuccessor)
            : new ReplacedCellEntry(tco, null, position, tuple, [element]);
    }

    // The places leading from a written tuple to an element of it, or of a tuple written inside it
    // (`let w = ((r, cells(3)([])), inner)`: 0, 1). Taken for a tuple of its own, the inner one was no
    // successor and its part had no owned slot (GRC_NO_REPLACEDNESTEDTUPLEELEMENT).
    private static IReadOnlyList<int>? PathToElement(Expr.TupleLit root, Expr.TupleLit tuple, int element)
    {
        if (ReferenceEquals(root, tuple))
        {
            return [element];
        }

        if (Environment.GetEnvironmentVariable("GRC_NO_REPLACEDNESTEDTUPLEELEMENT") is not null)
        {
            return null;
        }

        for (int i = 0; i < root.Elements.Count; i++)
        {
            if (root.Elements[i] is Expr.TupleLit inner && PathToElement(inner, tuple, element) is { } rest)
            {
                return [i, .. rest];
            }
        }

        return null;
    }

    // Whether no successor of this back edge can hold the element the earlier turn's tuple held.
    private bool IsReplacedElementOutOfReach(PendingTcoReset info, ReplacedCellEntry entry)
    {
        if (entry is not { Tuple: not null, Path: { } path } || info.Tco.Body is not { } body)
        {
            return false;
        }

        List<string> parameters = info.Tco.ParamNames;
        HashSet<int> scalar = [.. Enumerable.Range(0, info.ArgTypes.Length).Where(index => CanArenaReset(Prune(info.ArgTypes[index])))];
        HashSet<int> holders = entry.LetName is null ? [entry.Position] : [];
        HashSet<string> tuples = new(StringComparer.Ordinal);
        HashSet<string> names = tuples;
        bool changed = true;
        while (changed)
        {
            tuples = [.. holders.Where(position => position < parameters.Count).Select(position => parameters[position])];
            if (entry.LetName is { } name)
            {
                tuples.Add(name);
            }

            names = NamesHoldingElement(body, tuples, path, parameters, info.Tco.FlowPolicy);
            HashSet<int> reached = CollectSelfCallPositionsMentioning(info.Tco.SelfName, parameters, body, names, info.Tco.FlowPolicy);
            reached.ExceptWith(scalar);
            changed = !reached.IsSubsetOf(holders);
            holders.UnionWith(reached);
        }

        if (!TupleHandedOnAsItIs(body, info.Tco.SelfName, parameters, entry, tuples, names, scalar, info.Tco.FlowPolicy))
        {
            return false;
        }

        HashSet<string> earlier = NamesHoldingElement(
            body,
            holders.Where(position => position < parameters.Count).Select(position => parameters[position]),
            path,
            parameters,
            info.Tco.FlowPolicy);
        return Enumerable.Range(0, info.ArgExpressions.Length).All(index =>
            scalar.Contains(index)
            || !FreeVars(info.ArgExpressions[index], new HashSet<string>(StringComparer.Ordinal)).Overlaps(earlier));
    }

    // The names that may hold the element of one of the tuples, or a part of it: as the derived
    // names of the loop's flow are found, but a tuple pattern matched on such a tuple itself binds
    // it only through the pattern at its own place.
    private static HashSet<string> NamesHoldingElement(Expr body, IEnumerable<string> tuples, IReadOnlyList<int> path, List<string> parameters, FlowCallPolicy policy)
    {
        HashSet<string> whole = new(tuples, StringComparer.Ordinal);
        HashSet<string> names = new(whole, StringComparer.Ordinal);
        List<HashSet<string>> derived = [names];
        List<Expr> nodes = [.. EnumerateFlowNodes(body).OfType<Expr>().Select(node => MatchingElementOnly(node, whole, path))];
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (Expr node in nodes)
            {
                changed |= AddDerivedBinders(node, derived, parameters, policy);
            }
        }

        return names;
    }

    private static Expr MatchingElementOnly(Expr node, HashSet<string> tuples, IReadOnlyList<int> path)
        => node is Expr.Match { Value: Expr.Var scrutinee } match && tuples.Contains(scrutinee.Name)
            ? match with
            {
                Cases = [.. match.Cases.Select(matchCase => matchCase with { Pattern = PatternAtPath(matchCase.Pattern, path) })],
            }
            : node;

    // A pattern that is no tuple before the path ends binds the element inside a larger value.
    private static Pattern PatternAtPath(Pattern pattern, IReadOnlyList<int> path)
    {
        foreach (int place in path)
        {
            if (pattern is not Pattern.Tuple tuple || place >= tuple.Elements.Count)
            {
                break;
            }

            pattern = tuple.Elements[place];
        }

        return pattern;
    }

    // Every self call hands the element on inside the whole tuple, by a name of it, and none of
    // those names is bound a second time.
    private static bool TupleHandedOnAsItIs(
        Expr body,
        string selfName,
        List<string> parameters,
        ReplacedCellEntry entry,
        HashSet<string> tuples,
        HashSet<string> names,
        HashSet<int> scalar,
        FlowCallPolicy policy)
    {
        // A tuple built from the earlier one's element (`let w = (js, cells(2)([]))`, `js` matched
        // out of the list's own place) moves it to a place the names no longer tell apart.
        if (names.Any(name => !string.Equals(name, entry.LetName, StringComparison.Ordinal) && FlowMentionsName(entry.Tuple!, name, parameters, policy, 0)))
        {
            return false;
        }

        bool found = entry.LetName is not null;
        foreach (Expr node in EnumerateFlowNodes(body).OfType<Expr>())
        {
            if (RebindsTuple(node, entry, tuples))
            {
                return false;
            }

            if (!TryUnwindSelfCall(node, selfName, parameters.Count, out List<Expr> arguments))
            {
                continue;
            }

            for (int position = 0; position < arguments.Count; position++)
            {
                Expr argument = arguments[position];
                found |= position == entry.Position && ReferenceEquals(argument, entry.Tuple);
                if (!scalar.Contains(position)
                    && !(argument is Expr.Var variable && tuples.Contains(variable.Name))
                    && names.Any(name => FlowMentionsName(argument, name, parameters, policy, 0)))
                {
                    return false;
                }
            }
        }

        return found;
    }

    private static bool RebindsTuple(Expr node, ReplacedCellEntry entry, HashSet<string> tuples)
    {
        switch (node)
        {
            case Expr.Let let:
                return tuples.Contains(let.Name) && !ReferenceEquals(let.Value, entry.Tuple);
            case Expr.LetResult letResult:
                return tuples.Contains(letResult.Name);
            case Expr.LetRecursive letRecursive:
                return tuples.Contains(letRecursive.Name);
            case Expr.Lambda lambda:
                return tuples.Contains(lambda.ParamName);
            case Expr.Match match:
                HashSet<string> binders = new(StringComparer.Ordinal);
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectPatternBinders(matchCase.Pattern, binders);
                }

                return binders.Overlaps(tuples);
            default:
                return false;
        }
    }
}
