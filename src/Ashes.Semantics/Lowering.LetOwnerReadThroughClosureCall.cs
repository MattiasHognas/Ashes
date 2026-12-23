using Ashes.Frontend;

namespace Ashes.Semantics;

// A `let` whose body ends in a call that is handed a closure over the binding
// (`let pair = (mk(n), 1) in app(given (v) -> match pair with | (a, _) -> a)`). The closure borrows
// the binding and may return a part of it as it is, and the call hands that part back without a
// reference of its own. The let released the binding at its end, before the function took its own
// reference to the result: the result was read after it was freed. When the result is a value of
// the contract's types that is not known to be owned, the let takes its reference before it
// releases the binding, a retain of a counted value and a counted copy of an arena one, and hands
// the result on as a value just produced (GRC_NO_LETOWNERREADTHROUGHCLOSURECALL).
public sealed partial class Lowering
{
    private readonly HashSet<OwnershipInfo> _ownersReadThroughClosureCalls = new(ReferenceEqualityComparer.Instance);

    private void MarkOwnerReadThroughClosureCall(Expr.Let let, bool runtimeManaged)
    {
        if (runtimeManaged
            && GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_LETOWNERREADTHROUGHCLOSURECALL") is null
            && EndsInCallHandedClosureOver(let.Body, let.Name, 0)
            && LookupOwnedValue(let.Name) is { } owner)
        {
            _ = _ownersReadThroughClosureCalls.Add(owner);
        }
    }

    private bool EndsInCallHandedClosureOver(Expr body, string ownerName, int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        switch (body)
        {
            case Expr.Let let:
                return !string.Equals(let.Name, ownerName, StringComparison.Ordinal)
                    && EndsInCallHandedClosureOver(let.Body, ownerName, depth + 1);
            case Expr.If conditional:
                return EndsInCallHandedClosureOver(conditional.Then, ownerName, depth + 1)
                    || EndsInCallHandedClosureOver(conditional.Else, ownerName, depth + 1);
            case Expr.Match match:
                return match.Cases.Any(matchCase => EndsInCallHandedClosureOver(matchCase.Body, ownerName, depth + 1));
            case Expr.Call call:
                return IsHandedClosureOver(call, ownerName);
            default:
                return false;
        }
    }

    // The binding itself as the argument (`let arg = (mk(n), mk(n + 1)) in viaParam(arg)`): the callee
    // may hand a closure over its parameter on and return what that closure returns, a part of the
    // argument with no reference of its own (GRC_NO_LETOWNERHANDEDTOCALL).
    private static bool HandsOwnerItselfToCall
        => Environment.GetEnvironmentVariable("GRC_NO_LETOWNERHANDEDTOCALL") is null;

    // A constructor applied to the binding (`let names = read(n) in In(last)(names)`) is no call: its
    // cell stores the binding with a reference of its own, and hands no part of it back. Inside a
    // loop's successor the back edge settles what such a cell holds: the loop's parameter beside the
    // binding, say. Taken for a call, the let copied the cell before releasing the binding, and the
    // reference the cell held to the parameter was released by nobody (GRC_NO_LETOWNERSTOREDINCELL).
    // Outside a successor the copy stays: ReleaseRetainsOfCopiedArenaCell releases behind it.
    private bool StoresBindingAsField(Expr.Call call)
        => Environment.GetEnvironmentVariable("GRC_NO_LETOWNERSTOREDINCELL") is null
            && _tcoArgumentDestination is not null
            && TryDescribeConstructorExpression(call, out _, out _, out _);

    private bool IsHandedClosureOver(Expr.Call call, string ownerName)
    {
        bool handsBindings = HandsOwnerItselfToCall && !StoresBindingAsField(call);
        Expr current = call;
        while (current is Expr.Call application)
        {
            if (application.Arg is Expr.Lambda or Expr.Var
                && (application.Arg is Expr.Lambda || handsBindings)
                && FreeVars(application.Arg, new HashSet<string>(StringComparer.Ordinal)).Contains(ownerName))
            {
                return true;
            }

            current = application.Func;
        }

        return false;
    }

    private bool ScopeReleasesOwnerReadThroughClosureCall()
    {
        if (_ownershipScopes.Count == 0 || _ownersReadThroughClosureCalls.Count == 0)
        {
            return false;
        }

        foreach (var (_, info) in _ownershipScopes.Peek())
        {
            if (!info.IsDropped && _ownersReadThroughClosureCalls.Contains(info))
            {
                return true;
            }
        }

        return false;
    }

    // The scope's result with a reference of its own, when the scope is about to release a binding
    // such a call was handed a closure over; -1 otherwise.
    private int OwnResultReadThroughClosureCall(TypeRef? resultType, int resultTemp)
    {
        if (resultType is null
            || resultTemp < 0
            || _inCoroutineBody
            || !ScopeReleasesOwnerReadThroughClosureCall()
            || CanArenaReset(Prune(resultType))
            || !(IsGeneralRcValueType(resultType) || CanNormalizeIntoOwnedRuntimeValue(resultType))
            || IsRuntimeManagedResultTemp(resultTemp))
        {
            return -1;
        }

        int ownedTemp = NormalizeViewingResultBeforeBackings(resultTemp, resultType);
        ReleaseRetainsOfCopiedArenaCell(resultTemp, ownedTemp);
        return ownedTemp;
    }
}
