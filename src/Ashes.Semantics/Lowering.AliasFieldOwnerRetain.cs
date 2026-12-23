using Ashes.Frontend;

namespace Ashes.Semantics;

// A heap field read out of an arena binding that borrows reference-counted owners
// (`let x = Rec(name = s, jobs = js) in st with jobs = x.jobs`, `s :: js` the matched list): the
// field is a part of an owner the arm releases at its end, and the aggregate storing it carried
// it out without a reference, so the function's result was copied from freed cells. A read of the
// whole binding already retained the owners it borrows; a read of one of its heap fields does the
// same (GRC_NO_ALIASFIELDOWNERRETAIN).
public sealed partial class Lowering
{
    private static bool AliasFieldOwnerRetainEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ALIASFIELDOWNERRETAIN") is null;

    private Expr.Var? AliasOrItsFieldRead(Expr argument, int storedTemp)
        => argument switch
        {
            Expr.Var variable => variable,
            Expr.QualifiedVar field
                when AliasFieldOwnerRetainEnabled
                    && IsHeapTemp(storedTemp)
                    && Lookup(field.Module) is Binding.Local or Binding.Scheme
                    && !TryGetTraitMethod(field, out _, out _)
                    && !_capabilitySymbols.ContainsKey(field.Module)
                => new Expr.Var(field.Module),
            _ => null,
        };

    private static bool AliasPartOwnerRetainEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ALIASPARTOWNERRETAIN") is null;

    // The same part taken out by a match instead of a field read
    // (`match x with | Rec { jobs = tail } -> st with jobs = tail`): the binder borrows what the
    // matched arena binding borrows, so storing it retains those owners too
    // (GRC_NO_ALIASPARTOWNERRETAIN).
    private void HandBorrowedOwnersToPartOfAlias(string binder, Expr matchValue)
    {
        if (AliasPartOwnerRetainEnabled
            && matchValue is Expr.Var matched
            && LookupOwnedValue(matched.Name) is { RuntimeManaged: false, IsDropped: false, BorrowedRuntimeOwners: { Count: > 0 } borrowed }
            && LookupOwnedValue(binder) is { RuntimeManaged: false, BorrowedRuntimeOwners: null } part)
        {
            part.BorrowedRuntimeOwners = borrowed;
        }
    }
}
