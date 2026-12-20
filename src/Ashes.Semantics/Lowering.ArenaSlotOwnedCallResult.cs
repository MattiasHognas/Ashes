using Ashes.Frontend;

namespace Ashes.Semantics;

// A foreign call's owned counted result handed straight to a loop parameter the loop keeps in the
// arena (`f(1)(rest)(path)(rel(root)(path))` with `relative` beside a list parameter that keeps it
// there): the slot releases nothing, so each iteration's counted string was left behind once the
// next one replaced it or a cons over it was normalized by copy. The result is copied into the
// arena and the counted original released, so the slot holds an arena value as its other
// successors do. Taken only for a result the call hands over newly produced and a copy proven
// complete, since the release behind it frees whatever the copy still names
// (GRC_NO_ARENASLOTOWNEDCALLRESULT).
public sealed partial class Lowering
{
    private static bool ArenaSlotOwnedCallResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASLOTOWNEDCALLRESULT") is null;

    private int CopySuccessorIntoArenaSlot(TcoContext tco, int index, Expr argument, int successorTemp, TypeRef successorType)
    {
        int normalizedTemp = CopyNormalizedSuccessorIntoArenaSlot(tco, index, successorTemp, successorType);
        return normalizedTemp != successorTemp
            ? normalizedTemp
            : CopyOwnedCallResultIntoArenaSlot(tco, index, argument, successorTemp, successorType);
    }

    private int CopyOwnedCallResultIntoArenaSlot(TcoContext tco, int index, Expr argument, int successorTemp, TypeRef successorType)
    {
        TypeRef type = Prune(successorType);
        if (!ArenaSlotOwnedCallResultEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || index >= tco.ParamSlots.Count
            || tco.IsRuntimeManagedSlot(tco.ParamSlots[index])
            || !IsForeignCallResult(argument, tco.SelfName)
            || type is not TypeRef.TStr
            || !_tempOwnershipFacts.TryGetValue(successorTemp, out LoweredTempOwnershipFact? fact)
            || fact is not
            {
                Representation: LoweredTempRepresentation.RuntimeRc,
                Ownership: LoweredTempOwnershipKind.NewlyProduced,
                Reason: LoweredTempOwnershipReason.KnownCallResult,
            })
        {
            return successorTemp;
        }

        int arenaCopyTemp = EmitDeepCopyBehindRelease(successorTemp, type);
        EmitRuntimeManagedChildDrop(successorTemp, type);
        return arenaCopyTemp;
    }
}
