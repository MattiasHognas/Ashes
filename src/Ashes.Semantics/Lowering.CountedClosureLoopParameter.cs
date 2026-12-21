using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool CountedClosureLoopParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDCLOSURELOOPPARAM") is null;

    // A closure parameter every back edge hands either itself or a call's counted closure result
    // (`go(i - 1)(mk(i))`): the result is owned by the iteration and nothing else releases it once
    // it is stored in an arena slot. Placed on the reference-counted heap, the slot releases its
    // predecessor at the back edge and its last value at the exit, as a rebuilt closure literal's
    // does. Known only once the body is lowered: every self-call's argument temp at the position
    // must be a counted result, and at least one self-call must hand a new closure.
    private bool IsCountedClosureCallResultPosition(TcoContext tco, int ordinal)
        => CountedClosureLoopParameterEnabled && IsClosureLoopPositionAccepted(tco, ordinal, [ordinal]);

    private bool IsClosureLoopPositionAccepted(TcoContext tco, int ordinal, HashSet<int> visiting)
    {
        bool sawCountedResult = false;
        foreach (PendingTcoReset reset in _pendingTcoResets.Values)
        {
            if (!ReferenceEquals(reset.Tco, tco))
            {
                continue;
            }

            if (ordinal >= reset.ArgTemps.Length)
            {
                return false;
            }

            if (reset.PassThrough[ordinal]
                || IdentitySelfHandOver(reset, ordinal)
                || reset.ArgExpressions[ordinal] is Expr.Var { Name: var name }
                    && ordinal < tco.ParamNames.Count
                    && string.Equals(name, tco.ParamNames[ordinal], StringComparison.Ordinal)
                    && Lookup(name) is Binding.Local { Slot: var slot }
                    && ordinal < tco.ParamSlots.Count
                    && slot == tco.ParamSlots[ordinal])
            {
                continue;
            }

            if (!reset.RuntimeManagedArgResults[ordinal] || reset.ArgExpressions[ordinal] is Expr.Lambda)
            {
                if (IdentityClosureLoopParameterEnabled
                    && IsIdentityClosureLoopArgument(reset, ordinal, visiting))
                {
                    sawCountedResult = true;
                    continue;
                }

                return false;
            }

            sawCountedResult = true;
        }

        return sawCountedResult;
    }
}
