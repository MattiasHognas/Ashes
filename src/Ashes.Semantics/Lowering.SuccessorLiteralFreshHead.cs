using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A list literal inside a self call's argument whose parameter is on the reference-counted heap: at
/// an arm of the successor (<c>loop(i + 1)(if c then [] else [cell(i)])</c>), bound or matched on the
/// way to it (<c>match ([cell(i)], i) with | (x, _) -> x</c>), or in the body of a helper inlined there
/// (<c>loop(i + 1)(cells(i))</c>). The back edge takes references of its own for whatever of the
/// literal the successor holds, so a head produced right there was released by nobody. It goes to an
/// owned slot the back edge releases behind the copy, as the head of a literal written as the whole
/// argument does (<c>GRC_NO_SUCCESSORLITERALFRESHHEAD</c>).
/// </summary>
public sealed partial class Lowering
{
    // A literal placed on the reference-counted heap owns its heads itself, and one that is a call's
    // argument keeps them in owned slots of its own.
    private bool IsSuccessorArenaLiteral(Expr.ListLit list, LoweredValueRequest request, bool countedParameter)
        => GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLITERALFRESHHEAD") is null
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, _tcoCtx)
            && destination.Loop.IsRuntimeManagedSlot(destination.Slot) == countedParameter
            && !_tcoArgumentCallLiterals.Contains(list)
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List);

    // For a parameter left in the arena the literal may be the parameter's value for any number of
    // rounds, so no back edge can release the head: the cell holds an arena copy and the head is
    // released behind it, as in the literal of a successor's join.
    private LoweredValue CopyFreshHeadIntoArenaSuccessorLiteral(Expr.ListLit list, LoweredValue head, LoweredValueRequest request)
    {
        TypeRef type = Prune(head.Type);
        return IsSuccessorArenaLiteral(list, request, countedParameter: false)
            && !_inCoroutineBody
            && IsNewlyProducedRcTemp(head.Temp)
            && !IsNotedFunctionTemp(_freshHeadsOwnedBySlot, head.Temp)
            && !CollectsCallArgumentRetain(head.Temp)
            && type is not TypeRef.TFun
            && !CanArenaReset(type)
            && !ContainsUnresolvedLayoutType(type, [])
            && EmitDeepCopyIsComplete(type)
                ? CreateLoweredValue(EmitArenaCopyOfReferenceCounted(head.Temp, type, releasesSource: true), head.Type)
                : head;
    }
}
