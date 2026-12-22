namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A call argument retained under the callee's flag while its type is still unresolved (`acc` in
    // `value :: values(r)(acc)`, a list only once the cons around the call is typed) may be the
    // empty list, which has no header to count in: the retain skips the null pointer.
    private bool ArgumentRetainMayMeetEmptyList(TypeRef argumentType)
        => Prune(argumentType) is TypeRef.TList
            || (Prune(argumentType) is TypeRef.TVar && Environment.GetEnvironmentVariable("GRC_NO_UNRESOLVEDARGUMENTRETAIN") is null);
}
