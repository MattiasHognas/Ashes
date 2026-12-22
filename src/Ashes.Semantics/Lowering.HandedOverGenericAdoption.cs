namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool HandedOverGenericAdoptionEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDGENERICADOPTED") is null;

    // The reference the generic-argument hand-over made (a retain or a copy of its own, registered
    // as never adopted) is passed as it is, under the callee's accepts flag, when its source is a
    // fresh value: a callee that reads the flag takes that reference for its own and may return it
    // as its result. The caller's release after the call then follows the flag it passed
    // (GRC_NO_HANDEDGENERICADOPTED); released regardless, the reference went twice, once by the
    // callee's result and once here.
    private void AdoptHandedOverGenericArgumentUnderPassedFlag(
        int originalArgumentTemp,
        int argumentTemp,
        int passedFlagTemp,
        int acceptsFlagTemp,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!HandedOverGenericAdoptionEnabled
            || passedFlagTemp < 0
            || passedFlagTemp != acceptsFlagTemp
            || argumentTemp != originalArgumentTemp)
        {
            return;
        }

        for (int i = consumedRuntimeArguments.Count - 1; i >= 0; i--)
        {
            if (consumedRuntimeArguments[i] is { AdoptionFlagTemp: >= 0 } argument
                && argument.Temp == argumentTemp
                && IsConstantZeroTemp(argument.AdoptionFlagTemp))
            {
                consumedRuntimeArguments[i] = argument with { AdoptionFlagTemp = passedFlagTemp };
                return;
            }
        }
    }

    private bool IsConstantZeroTemp(int temp)
    {
        for (int i = _inst.Count - 1; i >= 0; i--)
        {
            if (_inst[i] is IrInst.LoadConstInt constant && constant.Target == temp)
            {
                return constant.Value == 0;
            }
        }

        return false;
    }
}
