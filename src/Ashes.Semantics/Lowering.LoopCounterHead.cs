using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A cell pushed onto the rest of the list a loop walks counts as such only when its head reads no
/// loop parameter: a value built from one may be released with that parameter's predecessor. The
/// loop's counter is a number and holds nothing, yet <c>loop(i + 1)(n)((i, x) :: rest)</c> kept its
/// list in the arena for it. The shape analysis has no types, but a counter shows: every self call
/// hands it on as itself or as arithmetic with a whole number written out, and one does the latter
/// (<c>GRC_NO_LOOPCOUNTERHEAD</c>).
/// </summary>
public sealed partial class Lowering
{
    private static HashSet<int> LoopCounters(string selfName, List<string> parameters, Expr body)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LOOPCOUNTERHEAD") is not null)
        {
            return [];
        }

        bool[] steps = new bool[parameters.Count];
        HashSet<int> counters = [.. Enumerable.Range(0, parameters.Count)];
        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is null || !TryUnwindSelfCall(node, selfName, parameters.Count, out List<Expr> arguments))
            {
                continue;
            }

            for (int position = 0; position < arguments.Count; position++)
            {
                bool step = IsWholeNumberStep(arguments[position]);
                steps[position] |= step;
                if (!step && !(arguments[position] is Expr.Var same && string.Equals(same.Name, parameters[position], StringComparison.Ordinal)))
                {
                    counters.Remove(position);
                }
            }
        }

        counters.RemoveWhere(position => !steps[position]);
        return counters;
    }

    // An operand written as a whole number makes the operator's result one: both sides have one type.
    private static bool IsWholeNumberStep(Expr expression)
        => expression switch
        {
            Expr.Add add => IsWholeNumber(add.Left) || IsWholeNumber(add.Right),
            Expr.Subtract subtract => IsWholeNumber(subtract.Left) || IsWholeNumber(subtract.Right),
            Expr.Multiply multiply => IsWholeNumber(multiply.Left) || IsWholeNumber(multiply.Right),
            Expr.Divide divide => IsWholeNumber(divide.Left) || IsWholeNumber(divide.Right),
            Expr.Modulo modulo => IsWholeNumber(modulo.Left) || IsWholeNumber(modulo.Right),
            _ => false,
        };

    private static bool IsWholeNumber(Expr expression)
        => expression is Expr.IntLit || IsWholeNumberStep(expression);

    // The parameters a pushed cell's head must not read: a name bound anew inside the loop is not in
    // the scope to begin with.
    private static IReadOnlyDictionary<string, int> WithoutLoopCounters(TcoParamFactsState state, IReadOnlyDictionary<string, int> parameterScope)
        => state.Counters.Count == 0
            ? parameterScope
            : parameterScope.Where(entry => !state.Counters.Contains(entry.Value)).ToDictionary(StringComparer.Ordinal);
}
