using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool WalkedParameterSuccessorRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WALKEDPARAMETERSUCCESSOR") is null;

    private static bool WalkedMatchLetRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WALKEDMATCHLET") is null;

    private static bool WalkedPredecessorRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WALKEDPREDECESSOR") is null;

    // Whether every self call of the loop hands the parameter at `index` the parameter itself or a
    // name a match binds out of it (or out of such a name, or a `let` whose value is one on every
    // path, see IsPartValue), as that
    // name is bound where the call is written: the parameter then only ever holds the loop's entry
    // value or a part of it, which predates every value an iteration produces. Every reference to
    // the loop must be a full self call outside any lambda.
    private bool SuccessorWalksItsParameter(PendingTcoReset info, int index)
    {
        if (!WalkedParameterSuccessorRuleEnabled
            || info.Tco.Body is not { } body
            || info.Tco.SelfName is not { } selfName
            || index >= info.Tco.ParamNames.Count)
        {
            return false;
        }

        List<string> parameters = info.Tco.ParamNames;
        int selfReferences = 0;
        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is null)
            {
                return false;
            }

            if (node is Expr.Var { Name: var name } && string.Equals(name, selfName, StringComparison.Ordinal))
            {
                selfReferences++;
            }
        }

        WalkedSuccessorScan scan = new(selfName, parameters.Count, index);
        ImmutableHashSet<string> parts = ImmutableHashSet.Create(StringComparer.Ordinal, parameters[index]);
        return scan.Walk(this, body, parts, 0) && scan.SelfCalls > 0 && scan.SelfCalls == selfReferences;
    }

    private sealed class WalkedSuccessorScan(string selfName, int parameterCount, int index, bool acceptsNames = false)
    {
        public int SelfCalls { get; private set; }

        // With acceptsNames, a self call may hand the parameter any plain name: how many do so with a
        // name that is no part of the parameter, every self call's arguments, and the arguments that
        // are parts.
        public int Named { get; private set; }

        public List<List<Expr>> Calls { get; } = [];

        public HashSet<Expr> WalkedArguments { get; } = new(ReferenceEqualityComparer.Instance);

        // Whether every self call under `expression` hands the parameter one of `parts`, the names that
        // are parts of it where `expression` is written.
        public bool Walk(Lowering lowering, Expr expression, ImmutableHashSet<string> parts, int depth)
        {
            if (depth > 512)
            {
                return false;
            }

            if (TryUnwindSelfCall(expression, selfName, parameterCount, out List<Expr> arguments))
            {
                return WalkSelfCall(lowering, arguments, parts, depth);
            }

            switch (expression)
            {
                case Expr.Lambda lambda:
                    return !ExprMentionsName(lambda, selfName, 0);
                case Expr.Let let:
                    ImmutableHashSet<string> afterLet = IsPartValue(lowering, let.Value, parts, depth)
                        ? parts.Add(let.Name)
                        : parts.Remove(let.Name);
                    return Walk(lowering, let.Value, parts, depth + 1) && Walk(lowering, let.Body, afterLet, depth + 1);
                case Expr.Match match:
                    if (!Walk(lowering, match.Value, parts, depth + 1))
                    {
                        return false;
                    }

                    foreach (MatchCase matchCase in match.Cases)
                    {
                        ImmutableHashSet<string> inCase = CaseParts(lowering, match.Value, matchCase.Pattern, parts);
                        if ((matchCase.Guard is { } guard && !Walk(lowering, guard, inCase, depth + 1))
                            || !Walk(lowering, matchCase.Body, inCase, depth + 1))
                        {
                            return false;
                        }
                    }

                    return true;
                default:
                    ImmutableHashSet<string> inner = parts.Except(lowering.BoundNames(expression));
                    return BinderScanChildren(expression).All(child => Walk(lowering, child, inner, depth + 1));
            }
        }

        private bool WalkSelfCall(Lowering lowering, List<Expr> arguments, ImmutableHashSet<string> parts, int depth)
        {
            SelfCalls++;
            Calls.Add(arguments);
            if (arguments[index] is not Expr.Var successor)
            {
                return false;
            }

            if (parts.Contains(successor.Name))
            {
                WalkedArguments.Add(successor);
            }
            else if (acceptsNames)
            {
                Named++;
            }
            else
            {
                return false;
            }

            return arguments.TrueForAll(argument => Walk(lowering, argument, parts, depth + 1));
        }

        // Whether a `let`'s value is, on every path, a part of the parameter or the empty list, which
        // holds nothing (`let rest = match names with | _ :: tail -> tail | [] -> []`): a name read
        // out of a part where the arm is written, or such a value chosen by a match or a conditional.
        private static bool IsPartValue(Lowering lowering, Expr value, ImmutableHashSet<string> parts, int depth)
        {
            if (value is Expr.Var source)
            {
                return parts.Contains(source.Name);
            }

            if (!WalkedMatchLetRuleEnabled || depth > 512)
            {
                return false;
            }

            return value switch
            {
                Expr.ListLit { Elements.Count: 0 } => true,
                Expr.If conditional => IsPartValue(lowering, conditional.Then, parts, depth + 1)
                    && IsPartValue(lowering, conditional.Else, parts, depth + 1),
                Expr.Match match => match.Cases.Count > 0 && match.Cases.All(matchCase =>
                    IsPartValue(lowering, matchCase.Body, CaseParts(lowering, match.Value, matchCase.Pattern, parts), depth + 1)),
                _ => false,
            };
        }

        // The names that are parts of the parameter inside an arm: the pattern's binders shadow what they
        // name, and are parts themselves when the scrutinee is one (or, for a tuple literal written in
        // place, when the element at the binder's position is one).
        private static ImmutableHashSet<string> CaseParts(Lowering lowering, Expr scrutinee, Pattern pattern, ImmutableHashSet<string> parts)
        {
            ImmutableHashSet<string> inCase = parts.Except(PatternBinderNames(pattern));
            if (scrutinee is Expr.Var source && parts.Contains(source.Name))
            {
                return inCase.Union(lowering.ValueBinderNames(pattern));
            }

            if (scrutinee is Expr.TupleLit tuple
                && pattern is Pattern.Tuple { Elements: var elements }
                && elements.Count == tuple.Elements.Count)
            {
                for (int position = 0; position < elements.Count; position++)
                {
                    if (tuple.Elements[position] is Expr.Var element && parts.Contains(element.Name))
                    {
                        inCase = inCase.Union(lowering.ValueBinderNames(elements[position]));
                    }
                }
            }

            return inCase;
        }
    }
}
