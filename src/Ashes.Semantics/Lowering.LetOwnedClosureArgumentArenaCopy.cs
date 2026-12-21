using Ashes.Frontend;

namespace Ashes.Semantics;

// A let-bound argument with no counted owner of its own (`let cases = makeCases(n) in
// (renderer(cases)(env), length(render(cases)))`: the call result's representation is decided at run
// time, and the owned slot holding it is released at the return) of a call whose escaping result may
// hold a closure the closure data gate declined. The walk for the owned slots the result reaches
// followed the call's argument into the slot, so the slot was never released and the value leaked.
// The caller hands the call an arena copy instead, as for an argument read from a counted owner
// (CopyBorrowedArgumentKeptByDeclinedClosureResult): the copier only borrows the argument and its
// result holds nothing of it, so the closure reads only the copy, which shares nothing with the
// original, and the original stays where it is for every later read and is released at the return
// (GRC_NO_LETOWNEDCLOSUREARGUMENTARENACOPY). Not in a loop body: a successor there is normalized onto
// the counted heap with references of its own, and a copy per iteration would only grow the arena.
public sealed partial class Lowering
{
    private static bool LetOwnedClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETOWNEDCLOSUREARGUMENTARENACOPY") is null;

    private bool IsMarkerReleasedLetArgument(string name, TypeRef type)
        => LetOwnedClosureArgumentArenaCopyEnabled
            && _tcoCtx is null
            && IsMarkerReleasedLetOwner(name, type);

    // The let owner shape the copy rule accepts, in or out of a loop body.
    private bool IsMarkerReleasedLetOwner(string name, TypeRef type)
        => type is not TypeRef.TFun
            && LookupOwnedValue(name) is
            {
                RuntimeManaged: false,
                PerceusPatternOwner: false,
                PlacedPatternOwnerRelease: null,
                ResultMayViewValue: false,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                CapturedByClosure: false,
                BorrowedByArenaClosure: false,
                ReleaseKind: ResourceReleaseKind.None,
            };

    private int EmitMarkerReleasedLetArgumentCopy(Expr argument, int argumentTemp, TypeRef type)
    {
        _arenaCopiedClosureArguments.Add(argument);
        int copyStart = _inst.Count;
        int copyTemp = EmitSharesNothingArenaCopy(argumentTemp, type);
        NoteCopierCallsResultIndependent(copyStart, argumentTemp);
        for (int index = copyStart; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.CallClosure { ArgTemp: int copied } copier && copied == argumentTemp)
            {
                _borrowedArgumentCalls.Add(copier);
            }
        }

        return copyTemp;
    }
}
