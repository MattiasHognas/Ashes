using Ashes.Frontend;

namespace Ashes.Semantics;

// A file that may have been closed or stored already and is named again: a choice behind a close of one
// of its files (`let k = if c then f else g`, `File.close(f)`, then `File.close(k)` or `(k, 1)`), one of
// them behind a close of the choice (`File.close(k)`, then `File.close(f)`), or `(g, 2)` behind an `if`
// that stored `g` on one branch. It is no certain second owner, so the program is accepted, and only the
// run knows. Where the file was given away, a read of the name answers an invalid handle in its place:
// closing it reaches no file and answers an `Error`, as reading it does, and a new owner has nothing to
// close. Who closes what stays as it is (GRC_NO_RELEASEDHANDLE).
public sealed partial class Lowering
{
    // What the file of a name may have been given away through: owners it may be the file of, those of
    // them that only perhaps let go of theirs, and its own owner when that only perhaps did.
    private sealed record GivenAway(List<OwnershipInfo> Released, List<OwnershipInfo> PerhapsReleased, OwnershipInfo? Partly)
    {
        // The locals with the handles of released names that have no owner.
        public List<int> UnownedSlots { get; init; } = [];

        public bool Never => Released.Count == 0 && PerhapsReleased.Count == 0 && Partly is null && UnownedSlots.Count == 0;
    }

    // The reads of a name passed to a function that closes it. The call notes its own release in front of
    // its argument's read, so what was given away before the call is kept with it.
    private readonly Dictionary<Expr, GivenAway> _readsHandedToNewOwner = new(ReferenceEqualityComparer.Instance);

    // The handle that stands for no resource, or null for a type whose operations may not be given one:
    // a number no file and no socket has, no address for the resources read through their handle, and an
    // address nothing has for a type with a declared destructor, whose calls are left out for it
    // (GRC_NO_RELEASEDDECLAREDRESOURCE).
    private long? InvalidHandleOf(string? resourceType)
        => resourceType switch
        {
            "FileHandle" or "Socket" => -1,
            "Process" or "TlsSocket" => 0,
            { } declared when _externalResourceDestructors.ContainsKey(declared)
                && Environment.GetEnvironmentVariable("GRC_NO_RELEASEDDECLAREDRESOURCE") is null => IrInst.CallExternal.GivenAwayResource,
            _ => null,
        };

    private GivenAway GivenAwayBefore(Expr.Var read)
        => new(
            ReleasedOwnersBehindChoice(read),
            CloseBehindChoiceEnabled && LookupOwnedValue(read.Name) is null
                ? [.. (BorrowedChoiceBoundTo(read.Name)?.Owners ?? BindingsThatMayHoldParameter(read.Name)).Where(IsReleaseKnownToTheRun)]
                : [],
            LookupOwnedValue(read.Name) is { } owner && IsReleaseKnownToTheRun(owner) ? owner : null)
        {
            UnownedSlots = ReleasedNamesOfSameChoice(read.Name),
        };

    // An owner that may have let go of its resource, whose flag tells whether it did.
    private bool IsReleaseKnownToTheRun(OwnershipInfo owner)
        => owner is { ReleasedOnSomePaths: true, ReleasedUnproven: false }
            && owner.FrameDepth == _lambdaDepth
            && ReferenceEquals(owner.CertainlyReleasedIn, TempNoteScopeKey);

    // A resource whose name may still be used, because only a binding chosen between it and others was
    // closed or stored (GRC_NO_USEBEHINDCLOSEDCHOICE).
    private bool MayBeUsedBehindClosedChoice(OwnershipInfo owner)
        => owner.ReleasedThroughChoice
            && IsReleaseKnownToTheRun(owner)
            && InvalidHandleOf(owner.TypeName) is not null
            && Environment.GetEnvironmentVariable("GRC_NO_USEBEHINDCLOSEDCHOICE") is null;

    // Asked in front of whatever else the read does to the owners.
    private int HandleUnlessReleased(Expr read, int handleTemp, TypeRef type)
    {
        _readsHandedToNewOwner.Remove(read, out GivenAway? noted);
        if (read is not Expr.Var variable
            || _collectInferredTraitElaboration
            || Environment.GetEnvironmentVariable("GRC_NO_RELEASEDHANDLE") is not null
            || InvalidHandleOf(GetResourceTypeName(Prune(type))) is not { } invalidHandle
            || (noted ?? GivenAwayBefore(variable)) is not { Never: false } givenAway)
        {
            return handleTemp;
        }

        int handedSlot = NewLocal();
        int invalidTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(invalidTemp, invalidHandle));
        Emit(new IrInst.StoreLocal(handedSlot, invalidTemp));
        string releasedLabel = NewLabel("resource_given_away");
        if (givenAway.Partly is { } partly)
        {
            int ownedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownedTemp, partly.OwnedFlagSlot));
            Emit(new IrInst.JumpIfFalse(ownedTemp, releasedLabel));
        }

        foreach (OwnershipInfo owner in givenAway.PerhapsReleased)
        {
            string otherLabel = NewLabel("resource_still_owned");
            int givenTemp = NewTemp();
            int ownedTemp = NewTemp();
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownedTemp, owner.OwnedFlagSlot));
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.CmpIntEq(givenTemp, ownedTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(givenTemp, otherLabel));
            EmitJumpWhenHandleOf(HandleSlotBehindChoice(variable.Name, owner), handleTemp, releasedLabel);
            Emit(new IrInst.Label(otherLabel));
        }

        foreach (OwnershipInfo owner in givenAway.Released)
        {
            EmitJumpWhenHandleOf(HandleSlotBehindChoice(variable.Name, owner), handleTemp, releasedLabel);
        }

        givenAway.UnownedSlots.ForEach(slot => EmitJumpWhenHandleOf(slot, handleTemp, releasedLabel));
        Emit(new IrInst.StoreLocal(handedSlot, handleTemp));
        Emit(new IrInst.Label(releasedLabel));
        int handedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(handedTemp, handedSlot));
        return handedTemp;
    }

    // A function literal that captures such a name (`close(f)`, then `given (u) -> close(k)`) knows
    // nothing of the release when it runs: its environment takes the invalid handle
    // (GRC_NO_RELEASEDHANDLECAPTURE).
    private int HandleUnlessGivenAwayBeforeCapture(Expr.Var read, int handleTemp, TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_RELEASEDHANDLECAPTURE") is null
            ? HandleUnlessReleased(read, handleTemp, type)
            : handleTemp;

    private int HandleSlotBehindChoice(string name, OwnershipInfo owner)
        => BorrowedChoiceBoundTo(name) is { } choice && choice.HandlesWhenBound.TryGetValue(owner, out int slot) ? slot : owner.Slot;

    // The number of a closed file goes to the next one opened, so a choice made behind a release that
    // may have happened is compared with what the owner still held there.
    private void NoteHandlesWhenBound(BorrowedResourceChoice choice)
    {
        foreach (OwnershipInfo owner in choice.Owners)
        {
            if (!IsReleaseKnownToTheRun(owner)
                || choice.Reached?.ReachesOuter == true
                || InvalidHandleOf(owner.TypeName) is not { } invalidHandle)
            {
                continue;
            }

            int heldSlot = NewLocal();
            int invalidTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(invalidTemp, invalidHandle));
            Emit(new IrInst.StoreLocal(heldSlot, invalidTemp));
            string releasedLabel = NewLabel("resource_gone_before_choice");
            int ownedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownedTemp, owner.OwnedFlagSlot));
            Emit(new IrInst.JumpIfFalse(ownedTemp, releasedLabel));
            int handleTemp = NewTemp();
            Emit(new IrInst.LoadLocal(handleTemp, owner.Slot));
            Emit(new IrInst.StoreLocal(heldSlot, handleTemp));
            Emit(new IrInst.Label(releasedLabel));
            choice.HandlesWhenBound[owner] = heldSlot;
        }
    }

    private void EmitJumpWhenHandleOf(int ownerSlot, int handleTemp, string label)
    {
        int ownerTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownerTemp, ownerSlot));
        int otherTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(otherTemp, handleTemp, ownerTemp));
        Emit(new IrInst.JumpIfFalse(otherTemp, label));
    }
}
