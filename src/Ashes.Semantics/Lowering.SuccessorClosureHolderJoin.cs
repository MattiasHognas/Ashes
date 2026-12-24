namespace Ashes.Semantics;

/// <summary>
/// A successor joined from arms of a type that holds closures in a list
/// (<c>match i % 3 with | 1 -> st | 2 -> boxed([made(i)]) | _ -> Box([made(i)])</c>), one arm a call's
/// counted result and another built in the arena, or read out of a name for the state. Such a type is no
/// result the contract hands over, so the arms were left as they were and the join belonged to nobody: the
/// back edge copied it with references of its own, and the call's result stayed behind, one value for
/// each round taking the arm. The back edge knows a complete counted copy of the type, since the
/// parameter it fills is counted, so the arms are normalized like those of any other type
/// (<c>GRC_NO_SUCCESSORCLOSUREHOLDERJOIN</c>).
/// </summary>
public sealed partial class Lowering
{
    private bool IsSuccessorClosureHolderJoin(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCLOSUREHOLDERJOIN") is null
            && IsClosureHolderThroughAggregate(type)
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, _tcoCtx)
            && destination.Loop.IsRuntimeManagedSlot(destination.Slot)
            && CanRuntimeManageTcoAdt((TypeRef.TNamedType)type);
}
