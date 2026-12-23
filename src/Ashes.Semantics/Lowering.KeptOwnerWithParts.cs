namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool KeptOwnerWithPartsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERWITHPARTS") is null;

    // A call can ask its callee for the counted parts of its tuple result (a one-word cell the
    // callee writes a mask into) and for the owners its arena result borrows (a two-word cell), and
    // the ownership word has room for one cell's address. The parts are asked for so the caller can
    // release them behind its copy of the tuple. A tuple holding a value of a non-regular type is
    // not copied, so such a call asks for the owners alone, and settles the parts itself: a callee
    // that sees the request hands them over as well, writing its mask over the accept word. The same
    // holds for a tuple holding a closure of a declined type (GRC_NO_NAMEDCLOSUREARENAHEAD).
    // A function the call can name that hands owners on is asked for them whatever the caller sees: in
    // its own type the closure or a part beside it is open, and the caller's instance's is not.
    private bool AsksForKeptOwnersInsteadOfParts(int[]? tupleResultParts, KeptOwnerContract contract, TypeRef resultType)
        => tupleResultParts is null
            || (KeptOwnerWithPartsEnabled
                && Prune(resultType) is TypeRef.TTuple tuple
                && (ReachesNonRegularType(tuple) || (NamedClosureArenaHeadEnabled && BorrowsOwnersBehindDeclinedClosure(tuple)) || AnswersWithOwnersBesideClosure(contract, tuple))
                && tupleResultParts.All(part => part < tuple.Elements.Count && IsTupleResultPartType(tuple.Elements[part])));

    // At the return of a function handing the parts of a generic tuple over: the owned values its
    // arena result reaches go to a caller that asks for them first, and their slots are cleared.
    // Each part handed over afterwards takes a reference of its own.
    private void HandOverKeptOwnersBesideParts(string label, TypeRef resultType, List<GeneralRcOwnedSlot> releasable)
    {
        if (KeptOwnerWithPartsEnabled)
        {
            HandOverKeptOwners(label, resultType, [.. _generalRcOwnedSlots.Except(releasable)]);
        }
    }

    // The parts a callee answering the owners' request handed over beside them: each is a reference
    // of this function's now, kept behind the result that holds the part.
    private void ReceivePartsBesideKeptOwners(KeptOwnerRequest request)
    {
        if (request.Parts.Length == 0 || Prune(request.ResultType) is not TypeRef.TTuple tuple)
        {
            return;
        }

        int maskTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(maskTemp, request.CellTemp, 0));
        foreach (int part in request.Parts)
        {
            string keptLabel = NewLabel("part_beside_kept_owners_not_handed");
            EmitJumpUnlessMaskBit(maskTemp, 1L << part, keptLabel);
            int partTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(partTemp, request.CallTemp, part * 8));
            KeepOwnerBehindArenaValue(partTemp, Prune(tuple.Elements[part]), request.CallTemp);
            Emit(new IrInst.Label(keptLabel));
        }
    }
}
