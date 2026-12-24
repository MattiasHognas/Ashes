namespace Ashes.Semantics;

/// <summary>
/// A let's value an arena closure in the let's result reads, in a function with loop scaffolding
/// (<c>(let ts = make(2) in Some(mkList(ts))) :: built(n - 1)</c>, the closure's type declined for
/// counted data). Outside a loop such an owner is moved into an owned slot at the return and handed
/// to the caller with the result (Lowering.UnifiedKeptOwners.cs); a slot of a loop would hold one
/// turn's value, so here the owner stayed unreleased for the rest of the program. It is pushed onto
/// a list beside the loop when the let ends: released at the return, or handed on with a result
/// that reaches the let's value (<c>GRC_NO_LOOPLETBEHINDESCAPINGCLOSURE</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool LoopLetBehindEscapingClosureEnabled =>
        System.Environment.GetEnvironmentVariable("GRC_NO_LOOPLETBEHINDESCAPINGCLOSURE") is null;

    private bool KeepsLoopLetBehindEscapingClosure(OwnershipInfo owner)
        => LoopLetBehindEscapingClosureEnabled
            && UnifiedKeptOwnersEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && (_tcoCtx ?? _generalRcBackEdgeLoop) is not null
            && _lambdaDepth > 0
            && owner.FrameDepth == _lambdaDepth
            && owner is
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                PerceusPatternOwner: false,
                PlacedPatternOwnerRelease: null,
                ArenaCellRetains: null,
                ParkedArenaCellRetains: null,
                Type: { } type,
            }
            && IsKeptOwnerReleasableType(type)
            && !ReachesNonRegularType(type)
            && !_generalRcOwnedSlots.Exists(owned => owned.Slot == owner.Slot);

    private void KeepLoopLetBehindEscapingClosure(OwnershipInfo owner, int resultTemp)
    {
        if (!KeepsLoopLetBehindEscapingClosure(owner))
        {
            return;
        }

        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owner.Slot));
        KeepOwnerBehindArenaValue(valueTemp, Prune(owner.Type!), resultTemp);
        HandLoopLetListOnBehindMixedResult(owner.Type!);
    }

    // A loop answering a value of a closure and counted fields (`let a = (let s = tx(i) in part(Run(
    // name = s, go = given (u) -> s))) in pong(i + 1)(n)(if c then a else st)`) hands on only the
    // lists known to hold no such value, and this one was left out: nobody got the lets' values. A
    // let's text or list of texts is none (GRC_NO_LOOPLETLISTHANDED).
    private void HandLoopLetListOnBehindMixedResult(TypeRef ownerType)
    {
        if (System.Environment.GetEnvironmentVariable("GRC_NO_LOOPLETLISTHANDED") is null && !HoldsMixedHolder(ownerType, 0))
        {
            _ = _parkedSuccessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
        }
    }

    // An arm of a match on the let's value names the same owner (`| x :: rest -> (Some(mk(x)), x,
    // rest)`). Kept at the arm's exit it counted as handed on in every other arm as well, and an arm
    // beside it whose closure read the let left it to nobody. The let's own end keeps it for all. A
    // second let naming the owner (`let y = mk(i) in if i % 2 == 0 then (let q = y in ..a function over
    // q..) else loop(i + 1)(st)`) is such an arm: kept at the end of `q`, the owner counted as handed
    // on in the other branch, whose back edge left it (GRC_NO_RENAMEDLETOWNEROUTERSCOPE).
    private bool LeavesLoopOwnerToOuterScope(OwnershipInfo owner)
        => (_keepingMatchArmOwners || Environment.GetEnvironmentVariable("GRC_NO_RENAMEDLETOWNEROUTERSCOPE") is null)
            && KeepsLoopLetBehindEscapingClosure(owner)
            && _ownershipScopes.Skip(1).Any(scope => scope.Values.Any(outer => ReferenceEquals(outer, owner)));
}
