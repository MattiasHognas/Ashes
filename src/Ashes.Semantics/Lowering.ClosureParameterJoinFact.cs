namespace Ashes.Semantics;

/// <summary>
/// A loop's closure parameter that every self-call rebuilds takes a counted slot before the body
/// is lowered, on the promise that each successor is built counted. The promise is checked at the
/// back edges: a successor the counted request declined stays in the arena, and the position loses
/// its slot (SuccessorClosureStaysInArena). An exit lowered before those back edges read the
/// parameter under the promise. Returned bare, its read carries no counted fact and the return
/// compares the result with the parameter at run time. Joined with a counted call result and bound
/// by a let (`let r = if c then mk(k) else f in r`), the join took the parameter's arm for counted,
/// the let became the owner of a counted closure, and the function returned it as a result that
/// borrows nothing: every owned slot was released behind what was, at run time, the arena closure
/// of the round before, which captures them.
/// <para>
/// Such a parameter's arm earns the join no counted fact
/// (<c>GRC_NO_PROMISEDCLOSUREPARAMETERJOIN</c>): the join stays mixed, its call arm is kept by the
/// rule for mixed joins, and the return hands the slots over as it does for the bare join.
/// </para>
/// </summary>
public sealed partial class Lowering
{
    private bool IsClosureParameterCountedOnPromise(Binding.Local local, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_PROMISEDCLOSUREPARAMETERJOIN") is null
            && Prune(resultType) is TypeRef.TFun
            && _tcoCtx is { } tco
            && tco.ParamFacts.TryGetValue(local.Slot, out TcoParamStaticFacts? facts)
            && facts.FreshClosureRebuild;
}
