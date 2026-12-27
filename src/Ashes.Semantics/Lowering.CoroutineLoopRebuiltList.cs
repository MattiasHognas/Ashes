namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A list position of an async loop whose successor conses onto a name that only aliases the
    // parameter (`let pair = (names, "p") in match pair with | (ys, s) -> loop(j - 1)(x :: ys)(..)`)
    // has none of the list ownership shapes, so it stayed in the arena while the loop's back edge
    // copied its successor onto the counted heap every round: nothing owned the copy the position
    // held when the loop answered. The position is placed on the counted heap like a list the loop
    // conses onto directly, which gives it an owner from the entry to every exit
    // (GRC_NO_COROUTINELOOPREBUILTLIST).
    private bool IsCoroutineLoopRebuiltList(TcoContext tco, TcoParamStaticFacts facts, TypeRef.TList list)
        => RuleSwitches.COROUTINELOOPREBUILTLIST
            && RuleSwitches.ASYNCCOROUTINEBACKEDGERESET
            && tco.CoroutineLoopFollowsContract
            && !facts.LoopInvariant
            && !facts.ConsumedListTail
            && CanRuntimeManageTcoListElement(list.Element);
}
