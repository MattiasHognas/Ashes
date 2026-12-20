using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A literal argument built on the reference-counted heap for one call (`threaded(20)((text, []))`)
/// and passed borrowed, as a value of the general contract is: the callee takes references of its
/// own to whatever it keeps, and nothing in the caller owns the literal, so its one reference
/// outlived the program. The caller releases it once the call's result is settled, as the owner of
/// a let-bound literal does at its scope's end. Only where the callee's result reaches no part of
/// the argument: a result that may borrow from it keeps the literal alive.
/// </summary>
public sealed partial class Lowering
{
    private static bool FreshBorrowedLiteralArgumentReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHBORROWEDLITERALARG") is null;

    private void ReleaseFreshBorrowedLiteralArgument(
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        bool freshUnreached,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!freshUnreached
            || !FreshBorrowedLiteralArgumentReleaseEnabled
            || !GeneralRcEnabled
            || StripOrSelf(argument) is not (Expr.TupleLit or Expr.ListLit or Expr.Cons)
            || DefinitionOf(argumentTemp) is not IrInst.Alloc { RuntimeManaged: true }
            || consumedRuntimeArguments.Exists(consumed => consumed.Temp == argumentTemp))
        {
            return;
        }

        consumedRuntimeArguments.Add(new ConsumedRuntimeArgument(argumentTemp, Prune(argumentType), PreserveEscapedChildren: false));
    }
}
