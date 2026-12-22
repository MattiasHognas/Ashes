namespace Ashes.Semantics;

/// <summary>
/// A known call's counted closure, of a type admitted to counted data, handed straight on under the
/// callee's adoption flag to a call whose result is no function (`ap(make(xs))`, `xs |> make |> ap`,
/// `make` copying its applied constrained closure onto the counted heap so the caller owns it,
/// OwnAdmittedClosureResult). A closure on its own gets no owned slot of the general contract, and
/// the handed-over release skips every closure, so a callee that did not adopt it left its one
/// reference to nobody. The reference waits in an owned slot, as one kept by an arena result does,
/// released once the function's result or the loop's successors hold references of their own; an
/// adopting callee consumed it, so the slot is left empty (GRC_NO_HANDEDCOUNTEDCLOSURESLOT).
/// </summary>
public sealed partial class Lowering
{
    private static bool HandedCountedClosureSlotRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDCOUNTEDCLOSURESLOT") is null;

    private void KeepHandedOverCountedClosureCallResultInOwnedSlot(int temp, TypeRef valueType, int adoptionFlagTemp)
    {
        if (!GeneralRcEnabled
            || !HandedCountedClosureSlotRuleEnabled
            || valueType is not TypeRef.TFun
            || !IsClosureDataAdmissible(valueType)
            || IsNotedFunctionTemp(_inlinedCallResultTemps, temp)
            || !_tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
            || fact is not
            {
                Representation: LoweredTempRepresentation.RuntimeRc,
                Ownership: LoweredTempOwnershipKind.NewlyProduced,
                Reason: LoweredTempOwnershipReason.KnownCallResult,
            })
        {
            return;
        }

        KeepHandedOverArgumentInOwnedSlot(temp, valueType, adoptionFlagTemp);
    }
}
