namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop parameter rebuilt as a closure literal on every self-call, whose type was known at the
    // loop's entry, is placed on the reference-counted heap before the body is lowered. That is not
    // its last word: a literal that turns out to stay in the arena (one capturing a pair a call made
    // of the parameter) takes the position back there once the body is lowered. A retain the body
    // emitted for the parameter meanwhile (`pair(f)(mk(i))`) then counted up a word in front of an
    // arena closure, which belongs to another value. The retain waits for the final placement as
    // that of a parameter placed after the body does: its flag is cleared when the position goes
    // back to the arena, and stays set otherwise (GRC_NO_EARLYPLACEDCLOSUREFLAG).
    private static bool IsEarlyPlacedClosurePosition(TcoContext tco, int slot)
        => tco.IsRuntimeManagedClosureSlot(slot)
            && tco.ParamFacts.TryGetValue(slot, out TcoParamStaticFacts? facts)
            && facts.FreshClosureRebuild
            && Environment.GetEnvironmentVariable("GRC_NO_EARLYPLACEDCLOSUREFLAG") is null;

    // Once the body is being lowered, only a closure position goes back to the arena. For any other
    // type the body's reads are taken for counted values as soon as the parameter is placed. The
    // loop's entry lets a sibling of an unsettled type block a placement, and decides with the flow
    // the body admits (WithdrawPlacementsTheBodysFlowBlocks), so what the body settles only unblocks
    // more.
    private static void AssertOnlyClosureLeavesTheHeap(TcoParamStaticFacts facts, TypeRef? type, TcoPlacementResolutionPoint resolutionPoint)
        => System.Diagnostics.Debug.Assert(
            type is TypeRef.TFun || resolutionPoint == TcoPlacementResolutionPoint.ProvisionalLoopEntry,
            $"Loop parameter '{facts.ParamName}' went back to the arena after its reads were lowered as counted.");

    // A read of such a parameter is not known to be a counted value either.
    private bool IsEarlyPlacedClosureParameter(Binding.Local local)
        => _tcoCtx is { } tco && IsEarlyPlacedClosurePosition(tco, local.Slot);

    private bool IsEarlyPlacedClosureArgument(int pendingParameterSlot)
        => pendingParameterSlot >= 0
            && _tcoCtx is { } tco
            && IsEarlyPlacedClosurePosition(tco, pendingParameterSlot);
}
