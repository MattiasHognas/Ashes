using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool JoinedListRebuildRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_JOINEDLISTREBUILD") is null;

    // A self-call argument that is a choice (an `if` or a `match`, usually the value of a `let` the
    // self-call passes on) is classified arm by arm: `let reaches = if c then compute(a) else known`
    // rebuilds the list from a call's result in one arm and hands the parameter on in the other, as
    // two self-calls would. Read as one unknown expression, the parameter stayed in the arena while
    // the join handed it a reference-counted call result that no iteration released.
    private static void RecordJoinedListRebuildEdge(
        TcoParamFactsState state,
        int ordinal,
        TcoSelfCallArgumentShape local,
        Expr structural,
        bool passesParameterItself,
        string parameterName,
        IReadOnlyDictionary<string, int> parameterScope)
        => RecordListRebuildEdge(
            state,
            ordinal,
            local,
            IsArenaSelfContainedListRebuildExpr(structural) || IsJoinedSelfContainedListRebuild(structural, parameterName),
            IsCallResultPartRebuild(structural, passesParameterItself, state)
                || IsJoinedFreshOrHandedOnListRebuild(structural, parameterName, ordinal, parameterScope));

    // The arm test is told whether a pattern on the way to the arm rebinds the parameter's name,
    // under which the name no longer hands the parameter on.
    private static bool IsJoinOfRebuildArms(Expr expression, string parameterName, Func<Expr, bool, bool> arm)
        => JoinedListRebuildRuleEnabled
            && expression is Expr.If or Expr.Match
            && JoinArmsSatisfy(expression, parameterName, arm, shadowed: false, 0);

    private static bool JoinArmsSatisfy(Expr expression, string parameterName, Func<Expr, bool, bool> arm, bool shadowed, int depth)
        => depth <= 64
            && expression switch
            {
                Expr.If conditional => JoinArmsSatisfy(conditional.Then, parameterName, arm, shadowed, depth + 1)
                    && JoinArmsSatisfy(conditional.Else, parameterName, arm, shadowed, depth + 1),
                Expr.Match match => match.Cases.All(matchCase => JoinArmsSatisfy(
                    matchCase.Body, parameterName, arm, shadowed || PatternBinds(matchCase.Pattern, parameterName), depth + 1)),
                _ => arm(expression, shadowed),
            };

    private static bool IsHandedOnParameter(Expr expression, bool shadowed, int ordinal, IReadOnlyDictionary<string, int> parameterScope)
        => !shadowed
            && expression is Expr.Var passed
            && parameterScope.TryGetValue(passed.Name, out int passedOrdinal)
            && passedOrdinal == ordinal;

    // Every arm builds the list afresh (a call's result, a literal, a cons onto one).
    private static bool IsJoinedSelfContainedListRebuild(Expr structural, string parameterName)
        => IsJoinOfRebuildArms(structural, parameterName, static (arm, _) => IsArenaSelfContainedListRebuildExpr(arm));

    // Every arm builds the list afresh or hands the parameter on.
    private static bool IsJoinedFreshOrHandedOnListRebuild(Expr structural, string parameterName, int ordinal, IReadOnlyDictionary<string, int> parameterScope)
        => IsJoinOfRebuildArms(structural, parameterName, (arm, shadowed) => IsArenaSelfContainedListRebuildExpr(arm)
            || IsHandedOnParameter(arm, shadowed, ordinal, parameterScope));

    // Every arm is a call's result or hands the parameter on: an accumulator edge per arm.
    private static bool IsJoinedAccumulatorEdge(Expr structural, string parameterName, int ordinal, IReadOnlyDictionary<string, int> parameterScope, IReadOnlySet<string> callResultParts)
        => IsJoinOfRebuildArms(structural, parameterName, (arm, shadowed) => arm is Expr.Call
            || IsHandedOnParameter(arm, shadowed, ordinal, parameterScope))
            || (JoinedMatchedTailRuleEnabled
                && JoinedListRebuildRuleEnabled
                && structural is Expr.If or Expr.Match
                && JoinArmsHandOnCallsOrTails(structural, parameterName, ordinal, parameterScope, shadowed: false, JoinedCallPartRuleEnabled ? callResultParts : new HashSet<string>(StringComparer.Ordinal), 0));

    // A part matched out of a call's result is a value this iteration received wherever an arm names
    // it (`| (a, b) -> loop(i + 1)(n)(if c then a else b)`), as it is where the self-call passes it
    // bare: the join takes a reference of its own to it, which a parameter left in the arena never
    // gave back (GRC_NO_JOINEDCALLPART).
    private static bool JoinedCallPartRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_JOINEDCALLPART") is null;

    private static bool JoinedMatchedTailRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_JOINEDMATCHEDTAIL") is null;

    // An arm may also hand on the tail a `_ :: tail` pattern matched out of the parameter: the join
    // takes a reference of its own to the value every arm yields, so the back edge releases the
    // predecessor whole and the tail survives in the successor.
    private static bool JoinArmsHandOnCallsOrTails(
        Expr expression,
        string parameterName,
        int ordinal,
        IReadOnlyDictionary<string, int> parameterScope,
        bool shadowed,
        IReadOnlySet<string> tails,
        int depth)
        => depth <= 64
            && expression switch
            {
                Expr.If conditional => JoinArmsHandOnCallsOrTails(conditional.Then, parameterName, ordinal, parameterScope, shadowed, tails, depth + 1)
                    && JoinArmsHandOnCallsOrTails(conditional.Else, parameterName, ordinal, parameterScope, shadowed, tails, depth + 1),
                Expr.Match match => match.Cases.All(matchCase => JoinArmsHandOnCallsOrTails(
                    matchCase.Body,
                    parameterName,
                    ordinal,
                    parameterScope,
                    shadowed || PatternBinds(matchCase.Pattern, parameterName),
                    ParameterTailsInArm(match, matchCase, parameterName, shadowed, tails),
                    depth + 1)),
                Expr.Var named when tails.Contains(named.Name) => true,
                _ => expression is Expr.Call || IsHandedOnParameter(expression, shadowed, ordinal, parameterScope),
            };

    private static HashSet<string> ParameterTailsInArm(
        Expr.Match match,
        MatchCase matchCase,
        string parameterName,
        bool shadowed,
        IReadOnlySet<string> tails)
    {
        var binders = new HashSet<string>(StringComparer.Ordinal);
        CollectPatternBinders(matchCase.Pattern, binders);
        var next = new HashSet<string>(tails.Where(name => !binders.Contains(name)), StringComparer.Ordinal);
        // A match of the choice itself may take the call's result apart (`loop(match (mk(i), mk(i + 1))
        // with | (a, b) -> if c then a else b)`).
        if (JoinedCallPartRuleEnabled)
        {
            next.UnionWith(CallResultPartBinders(match.Value, matchCase.Pattern, binders, new Dictionary<string, Expr>(StringComparer.Ordinal)));
        }

        // The tail of such a part, or of a tail, is retained by the join as the part is.
        if (match.Value is Expr.Var scrutinee
            && (tails.Contains(scrutinee.Name)
                ? JoinedCallPartRuleEnabled
                : !shadowed && string.Equals(scrutinee.Name, parameterName, StringComparison.Ordinal))
            && matchCase.Pattern is Pattern.Cons { Tail: Pattern.Var tail })
        {
            next.Add(tail.Name);
        }

        return next;
    }
}
