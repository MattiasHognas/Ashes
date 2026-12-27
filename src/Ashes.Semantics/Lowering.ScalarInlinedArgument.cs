namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A scalar argument of an inlined call names no counted cell, whatever its temp is recorded as:
    // a call whose callee hands its result over counted is recorded as an owned value by the
    // callee's contract alone, also where the result type is a number at this call
    // (`lookup(name)(pairs)` with `lookup : Str -> List((Str, a)) -> a` read at `a = Int`). The
    // release behind the inlined body passes such an argument
    // (GRC_NO_SCALARINLINEDARGUMENTNORELEASE).
    private bool IsScalarInlinedArgument(TypeRef argumentType)
        => RuleSwitches.SCALARINLINEDARGUMENTNORELEASE && CanArenaReset(Prune(argumentType));
}
