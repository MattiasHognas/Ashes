using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop-invariant string parameter whose only escaping uses are fields of records or variants
    // with a closure field stays the caller's arena value. Such a record is built in the arena and
    // releases nothing, or, when its closure type is admitted to reference-counted data, copies the
    // string into a reference of its own as it is built; either way a copy made at loop entry is not
    // needed, and in the arena case it would keep the reference the record takes after the loop
    // releases its own (`GRC_NO_CLOSURERECORDSTRINGPARAM`). Comparisons and the parameter's own
    // position at a self-call do not escape.
    private bool IsStringKeptOnlyByClosureRecords(TcoContext tco, TcoParamStaticFacts facts)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSURERECORDSTRINGPARAM") is not null
            || !facts.LoopInvariant
            || tco.Body is not { } body)
        {
            return false;
        }

        var walk = new ClosureRecordStringWalk(facts.ParamName, facts.ParameterOrdinal, tco.SelfName, tco.ParamNames.Count);
        return !ClosureRecordStringEscapes(body, walk) && walk.ClosureRecordFields > 0;
    }

    private sealed class ClosureRecordStringWalk(string name, int ordinal, string selfName, int parameterCount)
    {
        public string Name { get; } = name;
        public int Ordinal { get; } = ordinal;
        public string SelfName { get; } = selfName;
        public int ParameterCount { get; } = parameterCount;
        public int ClosureRecordFields { get; set; }

        // Any read inside a self-call's arguments escapes, a comparison included.
        public bool StrictSelfCallArguments { get; init; }

        public bool IsParameter(Expr expr)
            => expr is Expr.Var { Name: var read } && string.Equals(read, Name, StringComparison.Ordinal);

        public bool Binds(string bound) => string.Equals(bound, Name, StringComparison.Ordinal);
    }

    // True when the parameter is read anywhere other than a comparison operand, its own position
    // at a self-call, or a field of a closure-field record.
    private bool ClosureRecordStringEscapes(Expr expr, ClosureRecordStringWalk walk)
    {
        switch (expr)
        {
            case Expr.Equal or Expr.NotEqual or Expr.LessThan or Expr.LessOrEqual
                or Expr.GreaterThan or Expr.GreaterOrEqual:
                return ComparisonOperands(expr).Any(operand =>
                    !walk.IsParameter(operand) && ClosureRecordStringEscapes(operand, walk));
            case Expr.RecordLit record when IsClosureFieldConstructor(record.TypeName):
                return record.Fields.Any(field => ClosureRecordFieldEscapes(field.Value, walk));
            case Expr.Call call when walk.StrictSelfCallArguments && TryUnwindSelfCall(call, walk.SelfName, walk.ParameterCount, out _):
                return ExprReferencesName(call, walk.Name);
            case Expr.Call call when TryUnwindSelfCall(call, walk.SelfName, walk.ParameterCount, out List<Expr> arguments):
                return arguments.Where((argument, position) =>
                        !(position == walk.Ordinal && walk.IsParameter(argument))
                        && ClosureRecordStringEscapes(argument, walk))
                    .Any();
            case Expr.If iff:
                return ClosureRecordStringEscapes(iff.Cond, walk)
                    || ClosureRecordStringEscapes(iff.Then, walk)
                    || ClosureRecordStringEscapes(iff.Else, walk);
            case Expr.Cons cons:
                return ClosureRecordStringEscapes(cons.Head, walk) || ClosureRecordStringEscapes(cons.Tail, walk);
            case Expr.TupleLit tuple:
                return tuple.Elements.Any(element => ClosureRecordStringEscapes(element, walk));
            case Expr.Let let:
                return ClosureRecordStringEscapes(let.Value, walk)
                    || (!walk.Binds(let.Name) && ClosureRecordStringEscapes(let.Body, walk));
            case Expr.Match match:
                return ClosureRecordStringEscapes(match.Value, walk)
                    || match.Cases.Any(matchCase =>
                        !PatternBinds(matchCase.Pattern, walk.Name)
                        && ((matchCase.Guard is { } guard && ClosureRecordStringEscapes(guard, walk))
                            || ClosureRecordStringEscapes(matchCase.Body, walk)));
            default:
                return ExprReferencesName(expr, walk.Name);
        }
    }

    private bool ClosureRecordFieldEscapes(Expr value, ClosureRecordStringWalk walk)
    {
        if (walk.IsParameter(value))
        {
            walk.ClosureRecordFields++;
            return false;
        }

        return ClosureRecordStringEscapes(value, walk);
    }

    private static Expr[] ComparisonOperands(Expr comparison) => comparison switch
    {
        Expr.Equal equal => [equal.Left, equal.Right],
        Expr.NotEqual notEqual => [notEqual.Left, notEqual.Right],
        Expr.LessThan lessThan => [lessThan.Left, lessThan.Right],
        Expr.LessOrEqual lessOrEqual => [lessOrEqual.Left, lessOrEqual.Right],
        Expr.GreaterThan greaterThan => [greaterThan.Left, greaterThan.Right],
        Expr.GreaterOrEqual greaterOrEqual => [greaterOrEqual.Left, greaterOrEqual.Right],
        _ => [],
    };
}
