namespace Ashes.Semantics;

// `paired(i - 1)(Pairs(f)([(i, f(Unit))]))`: the back edge copies the arena cells of the successor
// and then releases what the literals in it hold, child by child, since an arena cell has no
// reference of its own. The pair is on the reference-counted heap here, because it owns the text a
// call answered. The copy shares such a pair with a reference of its own, and the release by
// children took the text away from the pair the next round reads. A counted cell a literal built is
// released as the one reference it is (GRC_NO_COUNTEDLITERALINSUCCESSOR).
public sealed partial class Lowering
{
    private bool TryReleaseCountedLiteralCell(int cellTemp, TypeRef type, int? storedTemp)
    {
        if (storedTemp is not int stored
            || type is not (TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TList)
            || DefinitionOf(stored) is not (IrInst.Alloc { RuntimeManaged: true } or IrInst.AllocAdt { RuntimeManaged: true })
            || Environment.GetEnvironmentVariable("GRC_NO_COUNTEDLITERALINSUCCESSOR") is not null)
        {
            return false;
        }

        // An owned slot of the round holding the cell releases it.
        if (!IsFreshHeadOwnedBySlot(stored) && !StoredIntoOwnedSlot(stored))
        {
            EmitRuntimeManagedTcoSourceChildDrop(cellTemp, type);
        }

        return true;
    }
}
