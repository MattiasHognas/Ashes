namespace Ashes.Semantics;

// A call reached through a closure whose result the caller normalizes into an owned counted graph
// (`loop(n - 1)(f(l)(v)(r))`, LowerCallConditionalNormalizeResult) handed to a loop parameter the
// loop keeps in the arena: the slot releases nothing, so each iteration's counted successor was
// left behind when the next one replaced it. The successor is copied into the arena and the counted
// graph released, so the slot holds an arena value as its other successors do. Taken only for a
// copy proven complete, since the release behind it frees whatever the copy still names
// (GRC_NO_ARENASLOTNORMALIZEDSUCCESSOR).
public sealed partial class Lowering
{
    private static bool ArenaSlotNormalizedSuccessorEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASLOTNORMALIZEDSUCCESSOR") is null;

    // The body and temp of the last result normalized into an owned graph on both of its branches.
    private (List<IrInst>? Body, int Temp) _lastNormalizedOwnedCallResult = (null, -1);

    private int CopyNormalizedSuccessorIntoArenaSlot(TcoContext tco, int index, int successorTemp, TypeRef successorType)
    {
        TypeRef type = Prune(successorType);
        if (!ArenaSlotNormalizedSuccessorEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || index >= tco.ParamSlots.Count
            || tco.IsRuntimeManagedSlot(tco.ParamSlots[index])
            || !ReferenceEquals(_lastNormalizedOwnedCallResult.Body, _inst)
            || _lastNormalizedOwnedCallResult.Temp != successorTemp
            || type is not TypeRef.TNamedType
            || !EmitDeepCopyIsComplete(type))
        {
            return successorTemp;
        }

        _lastNormalizedOwnedCallResult = (null, -1);
        int arenaCopyTemp = EmitDeepCopyBehindRelease(successorTemp, type);
        EmitRuntimeManagedChildDrop(successorTemp, type);
        return arenaCopyTemp;
    }
}
