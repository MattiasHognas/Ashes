namespace Ashes.Semantics;

// A loop consing a call's counted result onto its accumulator, the result holding a closure whose
// function type the closure data gate declines (`keep(i - 1)(two(i)(i) :: acc)`, `two` returning a
// closure in a tuple). The accumulator stays in the arena, its cells release nothing, and the owned
// slot such a head goes to holds one iteration's value: every earlier one was overwritten there and
// left to nobody. Each head goes onto the list of owners kept beside the loop instead, released at
// the function's return unless its result reaches the head, and handed on with a result that does,
// as the head of a loop over a non-regular type is. A cell built outside any loop keeps such a head
// the same way (GRC_NO_DECLINEDCLOSUREACCUMULATORHEAD).
public sealed partial class Lowering
{
    private static bool DeclinedClosureAccumulatorHeadEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCLOSUREACCUMULATORHEAD") is null;

    // A callee with more than one list of owners hands them over together, as a tuple of the lists.
    // A function returning that callee's result received the tuple and hands it on as it does a
    // single list.
    private static bool IsReceivedOwnerLists(GeneralRcOwnedSlot owned)
        => DeclinedClosureAccumulatorHeadEnabled
            && owned is { HandedOwnersOf: >= 0, Type: TypeRef.TTuple tuple }
            && tuple.Elements.All(element => element is TypeRef.TList);

    private bool KeepsFreshHeadOfDeclinedClosureAccumulator(LoweredValue head)
    {
        if (!DeclinedClosureAccumulatorHeadEnabled
            || !BorrowsOwnersBehindDeclinedClosure(head.Type)
            || ReachesNonRegularType(Prune(head.Type))
            || !IsNewlyProducedRcTemp(head.Temp)
            || CollectsCallArgumentRetain(head.Temp)
            || !(LowersLoopAccumulator() || (_tcoCtx is null && GeneralRcEnabled && !_inCoroutineBody)))
        {
            return false;
        }

        KeepOwnerBehindArenaValue(head.Temp, Prune(head.Type), head.Temp);
        NoteFreshHeadOwnedBySlot(head.Temp);
        return true;
    }
}
