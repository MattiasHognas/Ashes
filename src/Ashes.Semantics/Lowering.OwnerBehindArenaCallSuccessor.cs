namespace Ashes.Semantics;

// A call answering the next state of a loop whose state type stays in the arena (a record with a
// closure, beside a stored generic thunk: `match ls(i) with | s :: js -> loop(i + 1)(n)(inner(0)(i %
// 3)(Run(name = "p", go = given (u) -> s, jobs = js)))`). What the call hands on may point into the
// list `ls(i)` answered, so the back edge held the round's reference to it back
// (GRC_NO_ARENASUCCESSORPARTS), and the next round stored over its slot: the list was left behind each
// round. As for an owner a call's closure borrowed, a second reference goes onto a list tied to
// the owner's slot at the self call, released when the loop returns or handed over with a result that
// reaches the slot, and the back edge releases the round's own (GRC_NO_OWNERBEHINDARENACALLSUCCESSOR).
public sealed partial class Lowering
{
    private void ParkOwnersBehindArenaCallSuccessors(TcoContext tco, PendingTcoReset info)
    {
        if (!GeneralRcEnabled
            || info.CoroutineLoop
            || Environment.GetEnvironmentVariable("GRC_NO_OWNERBEHINDARENACALLSUCCESSOR") is not null)
        {
            return;
        }

        List<int> answers = [.. Enumerable.Range(0, Math.Min(info.ArgTemps.Length, tco.ParamSlots.Count))
            .Where(index => !info.PassThrough[index]
                && IsArenaKeptStateType(Prune(info.ArgTypes[index]))
                && tco.ParamPlacements[tco.ParamSlots[index]].Current?.Representation != TcoPlacementRepresentation.RuntimeRc
                && DefinitionOf(info.ArgTemps[index]) is IrInst.CallClosure or IrInst.CallKnown)
            .Select(index => info.ArgTemps[index])];
        if (answers.Count == 0)
        {
            return;
        }

        HashSet<int>? reachedSlots = null;
        foreach (OwnershipInfo owned in info.IterationOwnedDrops)
        {
            if (!IsPlainRuntimeManagedData(owned)
                || owned.Type is not { } type
                || info.BorrowedByCallClosureHandedOn.ContainsKey(owned)
                || NoSuccessorCanHoldPartOf(info, Prune(type), [], successorsNormalized: false, useParameterParts: false)
                || !(reachedSlots ??= LocalSlotsReachingTemps(answers)).Contains(owned.Slot))
            {
                continue;
            }

            info.BorrowedByCallClosureHandedOn[owned] = TryParkOwnerBorrowedByCallClosure(owned, insideAnotherValue: true, borrowingParameters: []);
        }
    }

    // A record, a constructor or a tuple holding a closure the program's function types do not admit to
    // counted data: no back edge ever copies it onto the counted heap.
    private bool IsArenaKeptStateType(TypeRef type)
        => type is TypeRef.TNamedType or TypeRef.TTuple or TypeRef.TList
            && !ContainsUnresolvedLayoutType(type, [])
            && !IsGeneralRcAdmissible(type);
}
