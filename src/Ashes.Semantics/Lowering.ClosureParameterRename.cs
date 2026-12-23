using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A `let` that only renames a closure parameter of the loop it stands in
/// (<c>let st = st0 in if i == n then st else go(i + 1)(n)(next)</c>; the loop of a mutually
/// recursive group binds a member's parameter that way when the member returns it) owns nothing:
/// the value is the loop's parameter, whose reference the parameter's own slot holds and the back
/// edge releases. Tracked as the owner of an arena closure, the name was cleaned up at the back
/// edge behind that release, which read the closure's header after it was freed: a crash under
/// reference-count poison, a read of reused memory in a plain run. The name borrows the parameter,
/// and so does a `let` renaming it in turn (<c>GRC_NO_CLOSUREPARAMETERRENAMEBORROWS</c>).
/// </summary>
public sealed partial class Lowering
{
    private readonly HashSet<(List<IrInst> Function, int Slot)> _closureParameterRenameSlots = [];

    private bool NoteClosureParameterRename(Expr.Let let, int slot, TypeRef valueType)
    {
        if (!OwnedClosureLoopParameterEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _tcoCtx is not { } tco
            || let.Value is not Expr.Var source
            || Prune(valueType) is not TypeRef.TFun function
            || !IsOwnedClosureParameterType(function)
            || Environment.GetEnvironmentVariable("GRC_NO_CLOSUREPARAMETERRENAMEBORROWS") is not null)
        {
            return false;
        }

        int sourceSlot = Lookup(source.Name) switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => -1,
        };
        if (sourceSlot < 0
            || !((tco.ParamSlots.Contains(sourceSlot) && !tco.IsRuntimeManagedClosureSlot(sourceSlot))
                || _closureParameterRenameSlots.Contains((_inst, sourceSlot))))
        {
            return false;
        }

        _ = _closureParameterRenameSlots.Add((_inst, slot));
        return true;
    }
}
