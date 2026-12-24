using Ashes.Frontend;

namespace Ashes.Semantics;

// A body lowered away from its definition (inlined into another function, or copied for the types or
// the reuse of a call) may name a top-level helper that is in no scope there, as long as the helper is
// inlined in turn. That needs a call: a helper handed on as a value (`let line n = said(ofList)([n])`,
// `line` inlined into a loop, `ofList` a closure over a library function) is looked up like any name,
// and the program was refused with ASH014, a use before the declaration, though it is declared above.
// Such a body stays where it is (GRC_NO_INLINEDHELPERVALUEUSE).
public sealed partial class Lowering
{
    // Whether each body reads each of the helpers only as the callee of a call with all its arguments.
    private readonly Dictionary<Expr, Dictionary<string, bool>> _helpersOnlyCalled = new(ReferenceEqualityComparer.Instance);

    private bool InlinesEveryUseOf(string helper, Expr body)
    {
        if (!_inlinableFunctions.TryGetValue(helper, out var inlinable))
        {
            return false;
        }

        if (Environment.GetEnvironmentVariable("GRC_NO_INLINEDHELPERVALUEUSE") is not null)
        {
            return true;
        }

        if (!_helpersOnlyCalled.TryGetValue(body, out Dictionary<string, bool>? known))
        {
            known = new Dictionary<string, bool>(StringComparer.Ordinal);
            _helpersOnlyCalled[body] = known;
        }

        if (!known.TryGetValue(helper, out bool onlyCalled))
        {
            // A node the walk does not know may hold a use it cannot see. The only one today is the
            // recursive group, which stands at the top level and in no helper's body.
            try
            {
                onlyCalled = IsOnlyCalled(body, helper, inlinable.Params.Count);
            }
            catch (NotSupportedException)
            {
                onlyCalled = false;
            }

            known[helper] = onlyCalled;
        }

        return onlyCalled;
    }

    // The bodies whose nested functions read each helper.
    private readonly Dictionary<Expr, Dictionary<string, bool>> _helpersReadInNestedFunctions = new(ReferenceEqualityComparer.Instance);

    // A function literal of the body, or an arm of its handler, is a function of its own and stands
    // neither in the argument the body is inlined into nor in the reuse arm: calls in it are ordinary
    // ones, and a helper that is in no scope there is not found (`let line n = let f s = ofList([s])
    // in f(n)` in a loop's argument). Inside a specialization every helper call is inlined, those of
    // nested functions as well (GRC_NO_INLINEDHELPERNESTEDUSE).
    private bool LeavesNestedUseOf(string helper, Expr body)
    {
        if (_inSpecialization || Environment.GetEnvironmentVariable("GRC_NO_INLINEDHELPERNESTEDUSE") is not null)
        {
            return false;
        }

        if (!_helpersReadInNestedFunctions.TryGetValue(body, out Dictionary<string, bool>? known))
        {
            known = new Dictionary<string, bool>(StringComparer.Ordinal);
            _helpersReadInNestedFunctions[body] = known;
        }

        if (!known.TryGetValue(helper, out bool read))
        {
            // A node the walk does not know may hold such a read, as above.
            try
            {
                read = ReadsInNestedFunction(body, helper, nested: false);
            }
            catch (NotSupportedException)
            {
                read = true;
            }

            known[helper] = read;
        }

        return read;
    }

    // A helper of a module read by its qualified name (`Ashes.Text.length(s)`) is no free name of the
    // body, and is in no scope there all the same: it was found missing only when the nested function
    // that calls it was lowered (`let size s = Ashes.Text.length(s) + k in size("ab")`, inlined into a
    // loop's argument), and the program was refused. Such a read counts as one by the helper's own name
    // (GRC_NO_INLINEDQUALIFIEDHELPERUSE).
    private bool QualifiedHelpersResolveHere(Expr body, HashSet<string> visited)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_INLINEDQUALIFIEDHELPERUSE") is not null)
        {
            return true;
        }

        foreach (Expr.QualifiedVar reference in AllNodesOf(body).OfType<Expr.QualifiedVar>())
        {
            if (Lookup(reference.Module) is not null
                || QualifiedValueBindingName(reference) is not { } helper
                || Lookup(helper) is not null
                || _topLevelFunctionRefs.ContainsKey(helper)
                || !_inlinableFunctions.TryGetValue(helper, out var nested))
            {
                continue;
            }

            if (!InlinesHelperCallHere(reference)
                || !InlinesEveryUseOf(helper, body)
                || LeavesNestedUseOf(helper, body)
                || (visited.Add(helper) && !InlinedBodyReferencesResolveHere(helper, nested.Params, nested.Body, visited)))
            {
                return false;
            }
        }

        return true;
    }

    private bool NamesHelper(Expr expression, string name)
        => expression switch
        {
            Expr.Var variable => string.Equals(variable.Name, name, StringComparison.Ordinal),
            Expr.QualifiedVar qualified => Environment.GetEnvironmentVariable("GRC_NO_INLINEDQUALIFIEDHELPERUSE") is null
                && string.Equals(QualifiedValueBindingName(qualified), name, StringComparison.Ordinal),
            _ => false,
        };

    private bool ReadsInNestedFunction(Expr expression, string name, bool nested)
    {
        if (expression is Expr.Var or Expr.QualifiedVar)
        {
            return nested && NamesHelper(expression, name);
        }

        bool inside = nested || expression is Expr.Lambda or Expr.Handle;
        bool read = false;
        _ = MapChildExpressions(expression, child =>
        {
            read = read || ReadsInNestedFunction(child, name, inside);
            return child;
        });
        return read;
    }

    // A name bound again inside the expression counts as a use, which only keeps the body in place.
    private bool IsOnlyCalled(Expr expression, string name, int parameterCount)
    {
        switch (expression)
        {
            case Expr.Var or Expr.QualifiedVar:
                return !NamesHelper(expression, name);
            case Expr.Call call:
                var arguments = new List<Expr>();
                Expr root = CollectCallArgs(call, arguments);
                bool rootIsCalled = NamesHelper(root, name) && arguments.Count == parameterCount;
                return (rootIsCalled || IsOnlyCalled(root, name, parameterCount))
                    && arguments.TrueForAll(argument => IsOnlyCalled(argument, name, parameterCount));
        }

        bool onlyCalled = true;
        _ = MapChildExpressions(expression, child =>
        {
            onlyCalled = onlyCalled && IsOnlyCalled(child, name, parameterCount);
            return child;
        });
        return onlyCalled;
    }
}
