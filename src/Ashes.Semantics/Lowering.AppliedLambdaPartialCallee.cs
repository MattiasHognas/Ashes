using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A lambda applied where it is written to a partial application of a known function
    // (`cases |> expandCases |> (given (expanded) -> expanded(env)(acc))`): inside the lambda, a call
    // through the parameter is a call of that function with the partial application's arguments
    // first, so a caller that copies the call's arena result settles the taken-over record behind the
    // copy as it does for a direct call (GRC_NO_APPLIEDLAMBDAPARTIALCALLEE).
    private static bool AppliedLambdaPartialCalleeRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_APPLIEDLAMBDAPARTIALCALLEE") is null;

    private readonly Dictionary<Expr.Lambda, (string Label, List<Expr> Prefix)> _appliedLambdaPartialCallees =
        new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<string, (string ParamName, int Slot, string Label, List<Expr> Prefix)> _partialCalleeParameters =
        new(StringComparer.Ordinal);

    private void NoteAppliedLambdaPartialCallee(Expr.Lambda lambda, IReadOnlyList<Expr> arguments)
    {
        if (TakenOverRecordRuleEnabled
            && AppliedLambdaPartialCalleeRuleEnabled
            && arguments.Count > 0
            && StripOrSelf(arguments[0]) is Expr.Call partial)
        {
            List<Expr> prefix = CallArguments(partial, out Expr root);
            if (TryResolveKnownFunctionLabel(root, out string label))
            {
                _appliedLambdaPartialCallees[lambda] = (label, prefix);
            }
        }
    }

    private void BindAppliedLambdaPartialCallee(Expr.Lambda lambda, string label, int argSlot)
    {
        if (_appliedLambdaPartialCallees.TryGetValue(lambda, out (string Label, List<Expr> Prefix) callee))
        {
            _partialCalleeParameters[label] = (lambda.ParamName, argSlot, callee.Label, callee.Prefix);
        }
    }

    // The known function and the arguments already applied to it, for a call root that is the
    // parameter of the innermost function being lowered, bound to such a partial application.
    private bool TryResolvePartialCalleeParameter(Expr root, out string label, out List<Expr> prefix)
    {
        label = "";
        prefix = [];
        if (StripOrSelf(root) is not Expr.Var variable
            || !_loweringFunctionLabels.TryPeek(out string? current)
            || !_partialCalleeParameters.TryGetValue(current, out (string ParamName, int Slot, string Label, List<Expr> Prefix) entry)
            || !string.Equals(entry.ParamName, variable.Name, StringComparison.Ordinal)
            || Lookup(variable.Name) is not Binding.Local { Slot: var slot }
            || slot != entry.Slot)
        {
            return false;
        }

        label = entry.Label;
        prefix = entry.Prefix;
        return true;
    }
}
