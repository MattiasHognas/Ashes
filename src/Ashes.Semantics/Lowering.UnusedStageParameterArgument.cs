using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A fresh counted argument passed to a top-level function's parameter that its body never names
/// (`deep(0)(mk(5))(mk(5))` where `deep` replaces `a` at every back edge and never reads it): the
/// parameter borrows, so the caller keeps the reference, yet no rule released it, since a borrowed
/// stage argument is normally held by the stage's closure environment. A parameter the body never
/// names is held by nothing, not even that environment, so the caller settles the argument as any
/// consumed one: released after a saturated call, parked when the call is still a function
/// (GRC_NO_UNUSEDSTAGEPARAMETERARGUMENT).
/// </summary>
public sealed partial class Lowering
{
    private static bool UnusedStageParameterArgumentReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNUSEDSTAGEPARAMETERARGUMENT") is null;

    private void ReleaseFreshArgumentOfUnusedParameter(
        Expr rootExpr,
        int argumentIndex,
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!UnusedStageParameterArgumentReleaseEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !IsFreshRuntimeArgument(argument, argumentTemp)
            || GetOwnedTypeName(Prune(argumentType)) is null
            || ContainsUnresolvedLayoutType(Prune(argumentType), [])
            || consumedRuntimeArguments.Exists(consumed => consumed.Temp == argumentTemp)
            || !CalleeNeverNamesParameter(rootExpr, argumentIndex))
        {
            return;
        }

        consumedRuntimeArguments.Add(new ConsumedRuntimeArgument(argumentTemp, Prune(argumentType), PreserveEscapedChildren: false));
    }

    // The callee is the top-level function whose ownership summary the call uses, no other of its
    // parameters takes the name of the one at this position, and its body does not read it.
    private bool CalleeNeverNamesParameter(Expr rootExpr, int argumentIndex)
    {
        rootExpr = RoutedRootOrigin(rootExpr);
        if (rootExpr is not Expr.Var callee
            || GetOwnershipSummaryForCallRoot(rootExpr) is not { } summary
            || TopLevelFunctionLambda(callee.Name) is not { } lambda
            || !_maFunctionKeyByLambda.TryGetValue(lambda, out FuncKey key)
            || !ReferenceEquals(GetOwnershipSummary(key), summary))
        {
            return false;
        }

        List<string> parameters = CollectLambdaParams(lambda);
        if (argumentIndex < 0
            || argumentIndex >= parameters.Count
            || !parameters.SequenceEqual(summary.Parameters, StringComparer.Ordinal))
        {
            return false;
        }

        string parameter = parameters[argumentIndex];
        return parameters.Count(name => string.Equals(name, parameter, StringComparison.Ordinal)) == 1
            && !FreeVars(GetInnermostBody(lambda), []).Contains(parameter)
            && !(FieldReadNamesParameterEnabled && ReadsFieldOf(GetInnermostBody(lambda), parameter));
    }

    // A field read off a parameter (`x.name`) names it. The free-variable walk takes the record of a
    // field read for a variable only where a scope binds it, which holds inside the callee and not at
    // the call asking here: a function that answered with `Run(name = x.name, go = x.go, jobs = [])`
    // passed for one that never reads `x`, and the caller released the fields the result holds
    // (GRC_NO_FIELDREADNAMESPARAMETER).
    private static bool FieldReadNamesParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FIELDREADNAMESPARAMETER") is null;

    private static bool ReadsFieldOf(Expr root, string name)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.QualifiedVar read
                && (string.Equals(read.Module, name, StringComparison.Ordinal)
                    || read.Module.StartsWith(name + ".", StringComparison.Ordinal)))
            {
                return true;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return false;
    }

    // The function a call routed to a copy compiled for its element types was written to call, by the
    // name the copy's closure is bound to at the call.
    private readonly Dictionary<string, Expr> _routedRootOrigins = new(StringComparer.Ordinal);

    // Such a copy (`lp(0)(0)(churn(2)([]))(held)` resulting in a list of `held`) has the body of the
    // function it was made from, so a parameter that body never names is unused in the copy too, and
    // the question is asked of the function itself (GRC_NO_UNUSEDPARAMETEROFROUTEDCALLEE).
    private Expr RoutedRootOrigin(Expr rootExpr)
        => Environment.GetEnvironmentVariable("GRC_NO_UNUSEDPARAMETEROFROUTEDCALLEE") is null
            && rootExpr is Expr.Var routed
            && _routedRootOrigins.TryGetValue(routed.Name, out Expr? origin)
                ? origin
                : rootExpr;

    private Expr.Lambda? TopLevelFunctionLambda(string name)
        => _specializableFunctions.TryGetValue(name, out (Expr.Lambda Lambda, string LinearParam, int ArgCount) recursive)
            ? recursive.Lambda
            : _totalityLambdasByName.GetValueOrDefault(name);
}
