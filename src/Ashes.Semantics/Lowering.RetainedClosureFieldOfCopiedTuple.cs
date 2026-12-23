namespace Ashes.Semantics;

// A tuple literal storing a let-bound counted closure beside a closure that holds it uncounted
// (`let g = single(xs) in (g, wrap(g)("c"))`) is an arena tuple, yet its element took a reference of
// its own to `g` when it was lowered. The function returns an independent copy of the tuple, whose
// elements are arena copies, and releases the slot of `g` behind it; the element's reference stayed
// with the abandoned literal. It is released with the slot
// (GRC_NO_RETAINEDCLOSUREFIELDOFCOPIEDTUPLE).
public sealed partial class Lowering
{
    private void ReleaseRetainedClosureFieldsOfCopiedTuple(int resultTemp, TypeRef result)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RETAINEDCLOSUREFIELDOFCOPIEDTUPLE") is not null
            || result is not TypeRef.TTuple tuple
            || ArenaLiteralTemp(resultTemp, 0) is not int literalTemp)
        {
            return;
        }

        List<int> offsets = [.. _inst.OfType<IrInst.StoreMemOffset>()
            .Where(store => store.BasePtr == literalTemp
                && store.OffsetBytes % 8 == 0
                && store.OffsetBytes / 8 < tuple.Elements.Count
                && Prune(tuple.Elements[store.OffsetBytes / 8]) is TypeRef.TFun
                && DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true }
                && !IsNotedFunctionTemp(_namedClosureReferencesKept, store.Source))
            .Select(store => store.OffsetBytes)];
        foreach (int offset in offsets)
        {
            string keptLabel = NewLabel("copied_tuple_field_not_retained");
            int fieldTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(fieldTemp, literalTemp, offset));
            EmitSkipUnlessReferenceCounted(fieldTemp, keptLabel);
            Emit(new IrInst.RcDrop(fieldTemp, "Function", RuntimeManaged: true));
            Emit(new IrInst.Label(keptLabel));
        }
    }
}
