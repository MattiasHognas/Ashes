namespace Ashes.Semantics;

/// <summary>
/// A tuple element read bare from a pattern owner whose type was still a type variable when the
/// tuple was lowered (`| [] -> (xs, acc)` in a loop whose state starts as `([], [])`) takes a
/// provisional string copy-out (<see cref="MaterializeEscapingStringTupleElement"/>), and the tuple
/// takes the owner's duplicate of that copy. The copy-out becomes a plain alias once the type turns
/// out not to be a string (<see cref="ResolveDeferredTupleMaterializations"/>), but only after the
/// owner's markers were placed: the copy hid the duplicate from the owner, so it stayed an unplaced
/// marker, and the tuple held a borrow of a part the loop's exit released with the parameter. The
/// caller read freed memory.
///
/// Where the element's type is already a resolved heap type other than a string when the owner is
/// placed, the copy-out becomes the alias there and the duplicate is placed with the owner's
/// others (a retain, or the arena copy a loop result takes of a pattern part). A string keeps its
/// copy; a type still unresolved, a scalar or a function keeps the deferred copy-out as before.
/// </summary>
public sealed partial class Lowering
{
    private static bool ResolvedOwnerMaterializationEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RESOLVEDOWNERMATERIALIZATION") is null;

    // True when the instruction at the index was a provisional copy-out of an alias of the owner and
    // is now that alias.
    private bool ResolveOwnerMaterializationAlias(int index, HashSet<int> aliases)
    {
        if (!ResolvedOwnerMaterializationEnabled
            || _inst[index] is not IrInst.CopyOutArena { DeferredElementType: { } deferred } copy
            || !aliases.Contains(copy.SrcTemp))
        {
            return false;
        }

        TypeRef type = Prune(deferred);
        if (type is TypeRef.TVar or TypeRef.TStr or TypeRef.TFun
            || CanArenaReset(type)
            || ContainsUnresolvedLayoutType(type, []))
        {
            return false;
        }

        IrInst replacement = new IrInst.Borrow(copy.DestTemp, copy.SrcTemp) { Location = copy.Location };
        _inst[index] = replacement;
        ReplaceEmittedTempOwnership(copy, replacement);
        _escapingStringMaterializations.Remove(copy);
        return aliases.Add(copy.DestTemp);
    }
}
