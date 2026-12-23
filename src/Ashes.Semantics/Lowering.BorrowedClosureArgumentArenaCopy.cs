using Ashes.Frontend;

namespace Ashes.Semantics;

// A variable argument read from a counted owner (`adder(first)` with `first` a part of a let-owned
// list) of a call whose escaping result may hold a closure the closure data gate declined: the
// arena closure may capture the argument and outlive the owner, so the owner was kept for the rest
// of the program (ArenaClosureOwnerKept). The caller hands the call an arena copy of the argument
// instead, made in the call's own arena window where the result's arena values are made, as a
// fresh argument's is (CopyArgumentKeptByDeclinedClosureResult); the owner is not marked borrowed
// and is released as usual, since nothing the result holds names it
// (GRC_NO_BORROWEDCLOSUREARGUMENTARENACOPY).
public sealed partial class Lowering
{
    private static bool BorrowedClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDCLOSUREARGUMENTARENACOPY") is null;

    // The arguments passed as arena copies, whose owners no closure the call returned reads.
    private readonly HashSet<Expr> _arenaCopiedClosureArguments = new(ReferenceEqualityComparer.Instance);

    private int CopyBorrowedArgumentKeptByDeclinedClosureResult(Expr argument, int argumentTemp, TypeRef argumentType)
    {
        TypeRef type = Prune(argumentType);
        if (!_inCoroutineBody
            && argument is Expr.Var letArgument
            && IsMarkerReleasedLetArgument(letArgument.Name, type)
            && ArgumentArenaCopySharesNothing(type))
        {
            return TryTakeReferenceBehindClosureCall(argument, argumentTemp, type) ? argumentTemp : EmitMarkerReleasedLetArgumentCopy(argument, argumentTemp, type);
        }

        if (!BorrowedClosureArgumentArenaCopyEnabled
            || !ArenaClosureOwnerKeptEnabled
            || _inCoroutineBody
            || argument is not Expr.Var variable
            || LookupOwnedValue(variable.Name) is not
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                ReleaseKind: ResourceReleaseKind.None,
            }
            || !ArgumentArenaCopySharesNothing(type))
        {
            return argumentTemp;
        }

        if (TryTakeReferenceBehindClosureCall(argument, argumentTemp, type))
        {
            return argumentTemp;
        }

        _arenaCopiedClosureArguments.Add(argument);
        return EmitSharesNothingArenaCopy(argumentTemp, type);
    }
}
