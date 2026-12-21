namespace Ashes.Semantics;

/// <summary>
/// A join inside a let-bound function whose type keeps a variable nothing in scope names (the error
/// type of the `Ok`s a linker step builds: `match rodata with | None -> Ok(code) | Some(r) ->
/// finish(r)`) was left as it was: its layout is unresolved, so an arm holding a callee's owned
/// reference-counted result beside an arena arm was never normalized, the function returned the mixed
/// value as an arena one, and the callee's result (the linked executable image) stayed behind.
///
/// Such a variable is read as `Never` at the join, as at the function's return
/// (<see cref="ResolvePhantomResultLayout"/>): no value of that type can reach the join, since
/// nothing in scope could have produced one. The join is then normalized as the substituted type.
/// </summary>
public sealed partial class Lowering
{
    private static bool JoinPhantomLayoutEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_JOINPHANTOMLAYOUT") is null;

    private TypeRef ResolveJoinPhantomLayout(TypeRef pruned)
    {
        if (!JoinPhantomLayoutEnabled
            || pruned is TypeRef.TFun
            || !ContainsUnresolvedLayoutType(pruned, [])
            || !_loweringFunctionLabels.TryPeek(out string? label))
        {
            return pruned;
        }

        return ResolvePhantomNormalizedResultLayout(label, ResolvePhantomResultLayout(label, pruned));
    }
}
