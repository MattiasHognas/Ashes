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

    // A loop returning a counted closure parameter from a match (`match fs with | [] -> best | ..`)
    // joins it with the zero of the match no arm took, which no caller ever sees: the exit hands the
    // parameter's reference over all the same, and the result is counted.
    private void MarkCountedClosureParameterResult(TcoContext tco, int bodyTemp)
    {
        bool parameter = false;
        if (CountedClosureLoopParameterEnabled
            && !IsRuntimeManagedResultTemp(bodyTemp)
            && DefinitionOf(bodyTemp) is IrInst.LoadLocal
            && JoinsCountedClosureParameters(tco, bodyTemp, ref parameter, 0)
            && parameter)
        {
            MarkRuntimeManagedTemp(bodyTemp);
        }
    }

    // A counted pair or constructor holding a closure is handed over at the exit the same way
    // (`| [] -> best | (f, i) :: rest -> let p = (f, i) in last(rest)(p)`): the loop took a reference
    // of its own to the first one at its entry. Unannounced, the caller copied the result and left it
    // behind (GRC_NO_COUNTEDHOLDERLOOPRESULT).
    private bool IsCountedClosureHolderParameter(TcoContext tco, int slot)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDHOLDERLOOPRESULT") is null
            && tco.IsRuntimeManagedSlot(slot)
            && tco.TryGetRuntimeManagedActiveSlot(slot, out _)
            && Prune(tco.GetRuntimeManagedType(slot)) is TypeRef.TTuple or TypeRef.TNamedType
            && HoldsClosurePart(tco.GetRuntimeManagedType(slot), 0);

    private bool JoinsCountedClosureParameters(TcoContext tco, int temp, ref bool parameter, int depth)
    {
        switch (DefinitionOf(temp))
        {
            case IrInst.LoadConstInt { Value: 0 }:
                return depth > 0;
            case IrInst.LoadLocal { Slot: int slot } when tco.IsRuntimeManagedClosureSlot(slot) || IsCountedClosureHolderParameter(tco, slot):
                parameter = true;
                return true;
            case IrInst.LoadLocal { Slot: int slot } when depth < 16:
                List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
                if (stores.Count == 0)
                {
                    return false;
                }

                foreach (IrInst.StoreLocal store in stores)
                {
                    if (!JoinsCountedClosureParameters(tco, store.Source, ref parameter, depth + 1))
                    {
                        return false;
                    }
                }

                return true;
            default:
                return false;
        }
    }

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
