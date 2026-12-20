using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A literal argument built on the reference-counted heap for one call (`threaded(20)((text, []))`)
/// and passed borrowed, as a value of the general contract is: the callee takes references of its
/// own to whatever it keeps, and nothing in the caller owns the literal, so its one reference
/// outlived the program. The caller releases it once the call's result is settled, as the owner of
/// a let-bound literal does at its scope's end. Where the callee's result may reach a part of the
/// argument (`threadedText` returning the tuple's string), the literal is released as any consumed
/// argument the result may reach: whole when the result is copied into an owned value first or its
/// type can hold none of the literal's parts, else spine-only, keeping the parts the result holds.
/// </summary>
public sealed partial class Lowering
{
    private static bool FreshBorrowedLiteralArgumentReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHBORROWEDLITERALARG") is null;

    private static bool ReachedFreshBorrowedLiteralArgumentReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_REACHEDFRESHLITERALARG") is null;

    private void ReleaseFreshBorrowedLiteralArgument(
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        (bool FreshBorrowed, bool ResultMayReach) placement,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!placement.FreshBorrowed
            || placement.ResultMayReach && !ReachedFreshBorrowedLiteralArgumentReleaseEnabled
            || !FreshBorrowedLiteralArgumentReleaseEnabled
            || !GeneralRcEnabled
            || !(IsFreshBorrowedLiteral(argument, argumentTemp) || IsOwnedInlinedCallResultArgument(argument, argumentTemp))
            || consumedRuntimeArguments.Exists(consumed => consumed.Temp == argumentTemp))
        {
            return;
        }

        consumedRuntimeArguments.Add(new ConsumedRuntimeArgument(argumentTemp, Prune(argumentType), PreserveEscapedChildren: placement.ResultMayReach));
    }

    private bool IsFreshBorrowedLiteral(Expr argument, int argumentTemp)
        => StripOrSelf(argument) is Expr.TupleLit or Expr.ListLit or Expr.Cons
            && DefinitionOf(argumentTemp) is IrInst.Alloc { RuntimeManaged: true };
}
