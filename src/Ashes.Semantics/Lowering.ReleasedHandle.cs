using Ashes.Frontend;

namespace Ashes.Semantics;

// A file that may have been closed or stored already and is stored again, or handed to a function that
// closes it (`let k = if c then f else g`, `File.close(f)`, then `(k, 1)`; or `(g, 2)` behind an `if`
// that stored `g` on one branch). It is no certain second owner, so the program is accepted, and only
// the run knows. Where the file was given away, an invalid handle is handed on in its place: the new
// owner's close reaches no file, and a read answers an error as for a closed one. Who closes what stays
// as it is (GRC_NO_RELEASEDHANDLE).
//
// Only a file's handle is a plain number that every operation may be given invalid: a TLS session and a
// process are read through their handle, and closing a socket looks its number up in a table.
public sealed partial class Lowering
{
    // The reads of a name whose value gets an owner that certainly closes it.
    private readonly HashSet<Expr> _readsHandedToNewOwner = new(ReferenceEqualityComparer.Instance);

    private int HandleUnlessReleased(Expr read, string name, int handleTemp, TypeRef type)
    {
        if (_collectInferredTraitElaboration
            || Environment.GetEnvironmentVariable("GRC_NO_RELEASEDHANDLE") is not null
            || !string.Equals(GetResourceTypeName(Prune(type)), "FileHandle", StringComparison.Ordinal))
        {
            return handleTemp;
        }

        List<OwnershipInfo> released = ReleasedOwnersBehindChoice(read);
        OwnershipInfo? partly = LookupOwnedValue(name) is { ReleasedOnSomePaths: true, ReleasedUnproven: false } owner
            && owner.FrameDepth == _lambdaDepth
            && ReferenceEquals(owner.CertainlyReleasedIn, TempNoteScopeKey)
                ? owner
                : null;
        if (released.Count == 0 && partly is null)
        {
            return handleTemp;
        }

        int handedSlot = NewLocal();
        EmitFlag(handedSlot, -1);
        string releasedLabel = NewLabel("resource_given_away");
        if (partly is not null)
        {
            int ownedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownedTemp, partly.OwnedFlagSlot));
            Emit(new IrInst.JumpIfFalse(ownedTemp, releasedLabel));
        }

        EmitJumpWhenReleased(handleTemp, released, releasedLabel);
        Emit(new IrInst.StoreLocal(handedSlot, handleTemp));
        Emit(new IrInst.Label(releasedLabel));
        int handedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(handedTemp, handedSlot));
        return handedTemp;
    }

    // Jumps when the handle is the one of an owner that let go of it.
    private void EmitJumpWhenReleased(int handleTemp, List<OwnershipInfo> released, string releasedLabel)
    {
        foreach (OwnershipInfo owner in released)
        {
            int ownerTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownerTemp, owner.Slot));
            int otherTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(otherTemp, handleTemp, ownerTemp));
            Emit(new IrInst.JumpIfFalse(otherTemp, releasedLabel));
        }
    }
}
