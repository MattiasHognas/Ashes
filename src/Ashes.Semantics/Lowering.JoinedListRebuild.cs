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
    private static bool IsJoinedAccumulatorEdge(Expr structural, string parameterName, int ordinal, IReadOnlyDictionary<string, int> parameterScope)
        => IsJoinOfRebuildArms(structural, parameterName, (arm, shadowed) => arm is Expr.Call
            || IsHandedOnParameter(arm, shadowed, ordinal, parameterScope));
}
