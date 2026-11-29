using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool CallPartAccumulatorEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CALLPARTACCUMULATOR") is null;

    // An arm of a match over a call's result that hands on a value its own pattern bound: a part of
    // the call's result. The join takes a reference of its own to the part (a retain when the part
    // is reference-counted, a copy when it is not) before the scrutinee is released, so the arm
    // assumes nothing about where the callee placed its result, nor which function the callee is:
    // a loop parameter or any other computed function is admitted as a named one is. A guard only
    // decides whether the arm is taken, and an arm handing on a local value bound outside the match
    // (not a loop parameter) is joined the same way, with a reference of its own.
    private static bool IsCallResultPartArm(Expr.Match match, MatchCase arm, IReadOnlyDictionary<string, int> parameterScope)
        => CallPartAccumulatorEnabled
            && match.Value is Expr.Call call
            && CallRoot(call) is Expr.Var callee
            && arm.Body is Expr.Var part
            && (ComputedCallPartArmEnabled
                ? PatternBinds(arm.Pattern, part.Name) || !parameterScope.ContainsKey(part.Name)
                : !parameterScope.ContainsKey(callee.Name) && arm.Guard is null && PatternBinds(arm.Pattern, part.Name));

    private static bool ComputedCallPartArmEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COMPUTEDCALLPARTARM") is null;

    private static Expr CallRoot(Expr.Call call)
    {
        Expr root = call;
        while (root is Expr.Call applied)
        {
            root = applied.Func;
        }

        return root;
    }
}
