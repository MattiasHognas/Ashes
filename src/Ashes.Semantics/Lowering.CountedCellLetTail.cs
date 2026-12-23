using Ashes.Frontend;

namespace Ashes.Semantics;

// A reference-counted list cell owns a reference of its tail, whatever names the tail. A tail read
// from a name was stored as it was unless the name held the function's own recursive result:
// `(let ts = make(n) in t :: ts) :: built(n - 1)` left the cell pointing at a list the let released
// on its way out, `let ts = t :: kept in step(n - 1)(ts)((t :: ts) :: acc)` at a cell of the arena,
// reclaimed under it, and `(t :: p) :: built(n - 1)(p)` at the caller's list, released once by the
// caller and once with every cell. Every named tail now goes the way a named recursive result does:
// the reference of a let that owns its list is duplicated, and a value with no owner here (a
// parameter, a let left in the arena) takes a reference when it is reference-counted and a copy
// sharing its reference-counted suffix when it is not (GRC_NO_COUNTEDCELLLETTAIL).
public sealed partial class Lowering
{
    private bool CountedCellOwnsNamedTail(Expr tail, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDCELLLETTAIL") is null
            && GeneralRcEnabled
            && !_inCoroutineBody
            && tail is Expr.Var variable
            && !(request.RuntimeTcoListTailSlot is { } tcoTailSlot
                && Lookup(variable.Name) is Binding.Local local
                && local.Slot == tcoTailSlot);

    // A list bound out of a pattern and read through the duplicate its placement made for an
    // aggregate: that duplicate is the cell's reference, and a second one was left to nobody
    // (GRC_NO_NAMEDTAILPATTERNDUPLICATE).
    private bool PatternDuplicateOwnsNamedTail(int tailTemp)
        => PatternTailDuplicateOwnsCellEnabled
            && PatternOwnerAggregateDuplicates.Contains(tailTemp)
            && Environment.GetEnvironmentVariable("GRC_NO_NAMEDTAILPATTERNDUPLICATE") is null;

    // A loop's parameter is placed only once its body is lowered, so the cell tests what it holds.
    // The successor of the parameter itself takes over the reference the back edge moves into it.
    private bool TryOwnLoopParameterTail(Expr tail, ref int tailTemp, TypeRef tailType)
    {
        if (TryResolveTcoParameterRead(tail, tailType, out _) is not { } local
            || Prune(tailType) is not TypeRef.TList list)
        {
            return false;
        }

        if (!(_loweringTcoBackEdgeArguments && local.Slot == _loweringTcoBackEdgeArgumentSlot)
            && !IsParameterReadNormalizationCopy(tailTemp)
            && CanTestRepresentation)
        {
            int parameterTemp = tailTemp;
            tailTemp = EmitReferenceOrCopy(parameterTemp, () => EmitRuntimeManagedTcoParamCopyByCopy(parameterTemp, list));
        }

        return true;
    }
}
