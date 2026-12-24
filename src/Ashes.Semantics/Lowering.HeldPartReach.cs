using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// What a value the walked body builds holds in which of its parts. The reach of a tuple, list or
/// constructor cell sums the reaches of its parts, and a pattern taking the cell apart extends every
/// path of that sum by a field: the first part of <c>(st, i)</c> then reads as a component of
/// <c>st</c>, though it is <c>st</c> itself. A function answering its parameter out of such a cell
/// (<c>let w = (st, 1) in match w with | (a, _) -> a</c>) was summarized as one keeping components
/// only, and its caller released the argument the result still is. The summed paths stay what
/// sharing and the parameter reach are read from; the parts add which parameters, and which paths of
/// them, a projection really yields (<c>GRC_NO_HELDPARTREACH</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool HeldPartReachEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HELDPARTREACH") is null;

    // `Itself` names the paths the value itself may be, `Anywhere` those it may be or hold at a depth
    // that is not known, and `Parts` what the fields of the cell it may be hold, by the segment a
    // projection of the field adds to a path (a field with a name is listed under it as well).
    private sealed record HeldParts(
        IReadOnlySet<string> Itself,
        IReadOnlySet<string> Anywhere,
        IReadOnlyDictionary<string, HeldParts> Parts)
    {
        // Cells nested deeper than this, and those of a cell with more parts than `MaxParts`, are
        // read as holding their paths anywhere: a compiler's states are records of records, and a
        // recursive function's summary would grow by a level each round.
        private const int MaxDepth = 2;
        private const int MaxParts = 32;

        private HashSet<string>? _allPaths;

        private static readonly IReadOnlySet<string> NoPaths = new HashSet<string>(StringComparer.Ordinal);
        private static readonly IReadOnlyDictionary<string, HeldParts> NoParts = new Dictionary<string, HeldParts>(StringComparer.Ordinal);

        public static HeldParts Empty { get; } = new(NoPaths, NoPaths, NoParts);

        private bool IsEmpty => Itself.Count == 0 && Anywhere.Count == 0 && Parts.Count == 0;

        public static HeldParts OfPaths(IEnumerable<string> paths)
        {
            HashSet<string> own = new(paths.Where(static path => !UntagRoot(path).StartsWith('#')).Select(PathClass), StringComparer.Ordinal);
            return own.Count == 0 ? Empty : new(own, NoPaths, NoParts);
        }

        public static HeldParts OfCell(IEnumerable<(string Segment, HeldParts Part)> parts)
        {
            List<(string Segment, HeldParts Part)> filled = [.. parts.Where(static entry => !entry.Part.IsEmpty)];
            int depth = filled.Sum(static entry => 1 + entry.Part.Parts.Count) > MaxParts ? 0 : MaxDepth - 1;
            Dictionary<string, HeldParts> held = new(StringComparer.Ordinal);
            foreach ((string segment, HeldParts part) in filled)
            {
                HeldParts bounded = part.Bounded(depth);
                held[segment] = held.TryGetValue(segment, out HeldParts? known) ? known.Or(bounded) : bounded;
            }

            return held.Count == 0 ? Empty : new(NoPaths, NoPaths, held);
        }

        // Every path the value is or holds.
        public IReadOnlySet<string> AllPaths()
        {
            if (Parts.Count == 0 && (Itself.Count == 0 || Anywhere.Count == 0))
            {
                return Itself.Count == 0 ? Anywhere : Itself;
            }

            return _allPaths ??= CollectPaths();
        }

        private HashSet<string> CollectPaths()
        {
            HashSet<string> paths = new(Itself, StringComparer.Ordinal);
            paths.UnionWith(Anywhere);
            foreach (HeldParts part in Parts.Values)
            {
                paths.UnionWith(part.AllPaths());
            }

            return paths;
        }

        public HeldParts Or(HeldParts other)
        {
            if (other.IsEmpty || ReferenceEquals(this, other))
            {
                return this;
            }

            if (IsEmpty)
            {
                return other;
            }

            Dictionary<string, HeldParts> parts = new(Parts, StringComparer.Ordinal);
            foreach ((string segment, HeldParts part) in other.Parts)
            {
                parts[segment] = parts.TryGetValue(segment, out HeldParts? known) ? known.Or(part) : part;
            }

            return new(Union(Itself, other.Itself), Union(Anywhere, other.Anywhere), parts);
        }

        // The value read out of one field.
        public HeldParts Field(string segment)
        {
            HeldParts read = new(Extended(Itself, segment), Anywhere, NoParts);
            return Parts.TryGetValue(segment, out HeldParts? part) ? read.Or(part) : read;
        }

        // The value read out of a field that is not known: a part of a path, or anything a part of
        // the cell is or holds.
        public HeldParts AnyField(string segment)
        {
            HashSet<string> anywhere = new(Anywhere, StringComparer.Ordinal);
            foreach (HeldParts part in Parts.Values)
            {
                anywhere.UnionWith(part.AllPaths());
            }

            return new(Extended(Itself, segment), anywhere, NoParts);
        }

        // What a value handed on by something that is not seen through may be or hold: a function
        // given as a parameter may answer its argument in a cell of its own
        // (`match f(st) with | (a, _) -> a`).
        public HeldParts Exposed()
            => new(NoPaths, new HashSet<string>(AllPaths().Select(static path => IsExposedRoot(path) ? path : ExposedTag + path), StringComparer.Ordinal), NoParts);

        // The same value held in a cell at a depth that is not known.
        public HeldParts Deepened() => IsEmpty ? this : new(NoPaths, AllPaths(), NoParts);

        // The paths of a summary, by parameter: a part of one is any part, and an element of a list
        // is kept apart from its spine.
        public HeldParts Summarized()
            => new(
                SummaryPaths(Itself),
                SummaryPaths(Anywhere),
                Parts.ToDictionary(static entry => entry.Key, static entry => entry.Value.Summarized(), StringComparer.Ordinal));

        // The value of a call whose callee's summary this is.
        public HeldParts Substituted(Func<string, HeldParts> argumentAt)
        {
            HeldParts result = Itself.Aggregate(Empty, (held, path) => held.Or(argumentAt(path)));
            result = Anywhere.Aggregate(result, (held, path) => held.Or(argumentAt(path).Deepened()));
            return result.Or(OfCell(Parts.Select(entry => (entry.Key, entry.Value.Substituted(argumentAt)))));
        }

        public bool SameAs(HeldParts other)
            => Itself.SetEquals(other.Itself)
                && Anywhere.SetEquals(other.Anywhere)
                && Parts.Count == other.Parts.Count
                && Parts.All(entry => other.Parts.TryGetValue(entry.Key, out HeldParts? part) && entry.Value.SameAs(part));

        private HeldParts Bounded(int depth)
        {
            if (Parts.Count == 0)
            {
                return this;
            }

            return depth == 0
                ? Deepened()
                : new(Itself, Anywhere, Parts.ToDictionary(static entry => entry.Key, entry => entry.Value.Bounded(depth - 1), StringComparer.Ordinal));
        }

        private static IReadOnlySet<string> Union(IReadOnlySet<string> left, IReadOnlySet<string> right)
        {
            if (left.Count == 0 || right.Count == 0)
            {
                return left.Count == 0 ? right : left;
            }

            return new HashSet<string>(left.Concat(right), StringComparer.Ordinal);
        }

        private static IReadOnlySet<string> Extended(IReadOnlySet<string> paths, string segment)
            => paths.Count == 0 ? NoPaths : new HashSet<string>(paths.Select(token => PathClass($"{token}/{segment}")), StringComparer.Ordinal);

        // A path below its root says only what a summary reads from it: a run of tails, an element, a
        // part below an element, or any part.
        private static string PathClass(string path)
        {
            int slash = path.IndexOf('/');
            if (slash < 0)
            {
                return path;
            }

            string below = path[(slash + 1)..];
            string part = (IsSpinePath(below), IsBelowElementPath(below)) switch
            {
                (true, true) => "/*",
                (true, false) => "/1",
                (false, true) => "/0/*",
                _ => "/0",
            };
            return path[..slash] + part;
        }

        private static IReadOnlySet<string> SummaryPaths(IReadOnlySet<string> paths)
            => paths.Count == 0 ? NoPaths : new HashSet<string>(paths.Select(SummaryPath), StringComparer.Ordinal);

        private static string SummaryPath(string path)
        {
            int slash = path.IndexOf('/');
            if (slash < 0)
            {
                return path;
            }

            string below = path[(slash + 1)..];
            return path[..slash] + (IsSpinePath(below) || IsBelowElementPath(below) ? "/*" : "/e");
        }
    }

    // What the value of a reach holds: its own account, or the paths it was summed from.
    private static HeldParts HeldBy(ResultReachState reach) => reach.Held ?? HeldParts.OfPaths(reach.Counts.Keys);

    // The parts of a sum or a join: tracked once a cell the body builds is among the values.
    private static HeldParts? MergeHeld(ResultReachState a, ResultReachState b)
        => a.Held is null && b.Held is null ? null : HeldBy(a).Or(HeldBy(b));

    private static bool SameHeld(ResultReachState a, ResultReachState b)
        => (a.Held is null && b.Held is null)
            || (a.Held is { } left && b.Held is { } right && left.SameAs(right));

    private static string FieldSegment(int field) => field.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // A constructor's field is read by its place in a pattern and by its name in a dotted read.
    private static IEnumerable<(string Segment, ResultReachState Part)> FieldParts(ConstructorSymbol? constructor, int index, ResultReachState part)
    {
        if (index >= 0)
        {
            yield return (FieldSegment(index), part);
        }

        if (constructor?.DeclaringSyntax.FieldNames is { } names && index >= 0 && index < names.Count)
        {
            yield return (names[index], part);
        }
    }

    // An update names its fields only: a field stands at its place in every record that has it.
    private IEnumerable<(string Segment, ResultReachState Part)> NamedFieldParts(string field, ResultReachState part)
        => _constructorSymbols.Values
            .Select(constructor => FindFieldIndex(constructor.DeclaringSyntax.FieldNames, field))
            .Where(static index => index >= 0)
            .Distinct()
            .Select(index => (FieldSegment(index), part))
            .Append((field, part));

    // The cell a record update builds: the updated fields hold their values, the others what the
    // target holds.
    private static ResultReachState HoldingUpdatedCell(ResultReachState reach, ResultReachState target, IEnumerable<(string Segment, ResultReachState Part)> parts)
        => HeldPartReachEnabled
            ? reach with { Held = HeldBy(target).AnyField("*").Or(HeldParts.OfCell(parts.Select(static part => (part.Segment, HeldBy(part.Part))))) }
            : reach;

    // The cell a tuple literal or a constructor application builds, `reach` being its parts' sum.
    private static ResultReachState HoldingCell(ResultReachState reach, IEnumerable<(string Segment, ResultReachState Part)> parts)
        => HeldPartReachEnabled
            ? reach with { Held = HeldParts.OfCell(parts.Select(static part => (part.Segment, HeldBy(part.Part)))) }
            : reach;

    // A tuple, or one list cell of a head and a tail.
    private ResultReachState ResultReachCell(IReadOnlyList<Expr> fields, Dictionary<string, ResultReachState> env, IReadOnlyDictionary<string, FuncKey> scope)
    {
        List<ResultReachState> parts = [.. fields.Select(field => ResultReach(field, env, scope))];
        return HoldingCell(WithRecordConstruction(SumReach(parts)), parts.Select(static (part, index) => (FieldSegment(index), part)));
    }

    // A list literal's first element is the head of its first cell; the others are somewhere below
    // the tail.
    private static ResultReachState HoldingElements(ResultReachState reach, List<ResultReachState> elements)
    {
        if (!HeldPartReachEnabled || elements.Count == 0)
        {
            return reach;
        }

        HeldParts later = elements.Skip(1).Aggregate(HeldParts.Empty, static (held, element) => held.Or(HeldBy(element)));
        return reach with { Held = HeldParts.OfCell([("0", HeldBy(elements[0])), ("1", later.Deepened())]) };
    }

    // The value a call answers: its callee's summary tells which argument stands where. An argument
    // without an entry is one the result holds nothing of.
    private static ResultReachState HoldingSummarizedParts(
        ResultReachState result,
        ResultReachState summary,
        Dictionary<string, ResultReachState> arguments)
    {
        if (summary.Held is not { } held)
        {
            return result;
        }

        Dictionary<string, HeldParts> values = new(StringComparer.Ordinal);
        return result with
        {
            Held = held.Substituted(path =>
            {
                if (!values.TryGetValue(path, out HeldParts? value))
                {
                    value = HeldAtSummaryPath(path, arguments);
                    values[path] = value;
                }

                return value;
            }),
        };
    }

    private static HeldParts HeldAtSummaryPath(string path, Dictionary<string, ResultReachState> arguments)
    {
        int slash = path.IndexOf('/');
        string root = slash < 0 ? path : path[..slash];
        if (!arguments.TryGetValue(UntagRoot(root), out ResultReachState argument))
        {
            return HeldParts.Empty;
        }

        HeldParts value = slash < 0 ? HeldBy(argument) : HeldBy(argument).AnyField(path[(slash + 1)..]);
        return IsExposedRoot(root) ? value.Exposed() : value;
    }
}
