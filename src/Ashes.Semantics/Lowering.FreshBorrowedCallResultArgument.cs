using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A call's counted result passed straight on, borrowed, to a call whose result is no function
/// (`value |> emitAdd(name)(rtOf(runtime))` with `rtOf` returning a record of scalars): a result of
/// the general contract is kept in an owned slot of the caller, but a record or constructor the call
/// copy-out treats as shallow gets none, and the borrowing callee takes no reference of its own. The
/// curry stage that stores it keeps it only in an arena environment, so its one reference outlived
/// the program. The caller releases it once the call's result is settled, as it does a fresh
/// borrowed literal argument. Taken only where the callee's result cannot reach the argument and
/// its reach account is complete (GRC_NO_FRESHBORROWEDCALLRESULTARG).
/// </summary>
public sealed partial class Lowering
{
    private static bool FreshBorrowedCallResultArgumentReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHBORROWEDCALLRESULTARG") is null;

    // The result type of the whole call whose argument is being lowered, after every collected argument.
    private TypeRef? _appliedCallFinalResultType;

    private void NoteAppliedCall(Expr.Call call, TypeRef finalResultType)
    {
        _declinedCopyCall = call;
        _appliedCallFinalResultType = finalResultType;
    }

    // Returns the temp the call passes: the argument itself, or a read of the owned slot it was
    // stored in (Lowering.CurryStageCallResultOwner).
    private int ReleaseFreshBorrowedArgument(
        (Expr Root, int Index) call,
        Expr argument,
        (int Original, int Passed) argumentTemps,
        TypeRef argumentType,
        (bool FreshBorrowed, bool ResultMayReach) placement,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        Expr rootExpr = call.Root;
        if (placement.FreshBorrowed)
        {
            ReleaseFreshArgumentOfUnusedParameter(rootExpr, call.Index, argument, argumentTemps.Original, argumentType, consumedRuntimeArguments);
        }

        ReleaseFreshBorrowedLiteralArgument(argument, argumentTemps.Original, argumentType, placement, consumedRuntimeArguments);
        ReleaseFreshBorrowedCallResultArgument(rootExpr, argument, argumentTemps.Original, argumentType, placement, consumedRuntimeArguments);
        KeepFreshBorrowedArgumentInOwnedSlot(argument, argumentTemps, argumentType, placement, consumedRuntimeArguments);
        return OwnCurryStageCallResultArgument(argument, argumentTemps, argumentType, placement.FreshBorrowed, consumedRuntimeArguments);
    }

    private void ReleaseFreshBorrowedCallResultArgument(
        Expr rootExpr,
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        (bool FreshBorrowed, bool ResultMayReach) placement,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!placement.FreshBorrowed
            || placement.ResultMayReach
            || !FreshBorrowedCallResultArgumentReleaseEnabled
            || !GeneralRcEnabled
            || !IsUnownedShallowCallResultArgument(argument, argumentTemp, argumentType)
            || !CalleeResultCannotHoldFreshBorrowedArgument(rootExpr, argumentType)
            || _appliedCallFinalResultType is null
            || Prune(_appliedCallFinalResultType) is TypeRef.TFun or TypeRef.TVar
            || consumedRuntimeArguments.Exists(consumed => consumed.Temp == argumentTemp))
        {
            return;
        }

        consumedRuntimeArguments.Add(new ConsumedRuntimeArgument(argumentTemp, Prune(argumentType), PreserveEscapedChildren: false));
    }

    private static bool UnholdingResultFreshBorrowedArgumentReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNHOLDINGRESULTFRESHBORROWEDARG") is null;

    // The callee's reach account is complete, or the whole call's result is of a type no part of the
    // argument fits in (an opaque handle from a callee whose account an unknown call inside it
    // spoiled): either way the result holds nothing of the argument.
    private bool CalleeResultCannotHoldFreshBorrowedArgument(Expr rootExpr, TypeRef argumentType)
        => GetOwnershipSummaryForCallRoot(rootExpr) is { } summary
            && (!summary.ResultPoisoned
                || UnholdingResultFreshBorrowedArgumentReleaseEnabled
                    && _appliedCallFinalResultType is { } finalResultType
                    && !ResultTypeMayHoldPartOf(finalResultType, argumentType));

    // A call's newly produced counted result that no owned slot of the caller keeps: a record or
    // constructor outside the general contract, not an inlined call's result (released by its own rule).
    private bool IsUnownedShallowCallResultArgument(Expr argument, int argumentTemp, TypeRef argumentType)
        => StripOrSelf(argument) is Expr.Call
            && Prune(argumentType) is TypeRef.TNamedType
            && !IsGeneralRcValueType(argumentType)
            && GetCallCopyOutKind(argumentType, out _, out _) == CopyOutKind.Shallow
            && !IsNotedFunctionTemp(_inlinedCallResultTemps, argumentTemp)
            && _tempOwnershipFacts.TryGetValue(argumentTemp, out LoweredTempOwnershipFact? fact)
            && fact is
            {
                Representation: LoweredTempRepresentation.RuntimeRc,
                Ownership: LoweredTempOwnershipKind.NewlyProduced,
                Reason: LoweredTempOwnershipReason.KnownCallResult or LoweredTempOwnershipReason.UnknownCallResult,
            };
}
