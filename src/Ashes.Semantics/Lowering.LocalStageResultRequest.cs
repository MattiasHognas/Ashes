using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A function a body binds with a plain `let` and calls through its local slot, whose last
    // applied stage returns a closure it made on the reference-counted heap, hands that closure over
    // when asked (HandOverFreshClosureResult). A call of it only ever asked a known top-level
    // function, so the closure (`let f = pairUp(1)`, its environment and the references it holds)
    // was returned unasked and owned by no one. Such a call asks too, found by the binding's own
    // stage entry label, and keeps the handed-over closure in an owned slot as any closure result
    // (GRC_NO_LOCALSTAGERESULTREQUEST).
    private readonly HashSet<string> _freshClosureHandOverLabels = new(StringComparer.Ordinal);

    private static bool LocalStageResultRequestEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOCALSTAGERESULTREQUEST") is null;

    private void NoteFreshClosureHandOverLabel(string label, int returnedTemp, int resultTemp)
    {
        if (returnedTemp != resultTemp)
        {
            _freshClosureHandOverLabels.Add(label);
        }
    }

    // The whole-result request of a call through a local function's slot whose applied stage
    // hands its fresh closure over; null when the callee is not such a binding.
    private int[]? LocalStageCalleeResultParts(Expr rootExpr, int argumentCount, TypeRef resultType)
    {
        if (!LocalStageResultRequestEnabled
            || !RequestsWholeClosureResult(resultType)
            || !TryResolveLocalStageEntryLabel(rootExpr, out string label))
        {
            return null;
        }

        for (int i = 1; i < argumentCount; i++)
        {
            if (!TryGetStageReturnedClosureLabel(label, out string next))
            {
                return null;
            }

            label = next;
        }

        return _freshClosureHandOverLabels.Contains(label) ? [] : null;
    }
}

public sealed partial class Lowering
{
    // A closure a callee handed over whole sits in an owned slot of this function; returned as it
    // is (OwnStageClosureResult keeps a counted closure), the slot's reference moves to the result,
    // as a parked closure argument's does, instead of being released under it.
    private void NoteHandedOverClosureResultSlot(GeneralRcOwnedSlot owned)
    {
        if (LocalStageResultRequestEnabled && owned.Type is TypeRef.TFun)
        {
            _parkedClosureArgumentSlots.Add(owned);
        }
    }
}
