using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool HandedOverFreshSourceReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDOVERFRESHSOURCE") is null;

    // The handed-over reference is a retain or a copy of its own, so a fresh source's reference
    // (a call result passed straight on, `makeNode(left)(key)(onHit(value))`) is still the caller's
    // to release once the result was copied out (GRC_NO_HANDEDOVERFRESHSOURCE).
    private int EmitHandedOverFreshOrBorrowedArgument(
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        bool freshSource = HandedOverFreshSourceReleaseEnabled && IsFreshRuntimeArgument(argument, argumentTemp);
        int handedOver = EmitHandedOverGenericStringArgument(argumentTemp, argumentType, consumedRuntimeArguments);
        if (freshSource)
        {
            consumedRuntimeArguments.Add(new ConsumedRuntimeArgument(
                argumentTemp, argumentType, PreserveEscapedChildren: false));
        }

        return handedOver;
    }

    private static bool TypeCopyHandedArgumentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TYPECOPYHANDEDARGUMENT") is null;

    // The generic roots of calls routed to a type copy, by the name the routed root is bound under.
    private readonly Dictionary<string, Expr> _typeCopyRootOrigins = new(StringComparer.Ordinal);

    // An aggregate or list passed to a type copy at a position its generic function leaves
    // quantified goes as it went to the generic function: an owned reference-counted reference, a
    // retain or a copy, released after the call. A raw arena aggregate would keep the pattern-owner
    // duplicates its construction took, which only such a copy withdraws (GRC_NO_TYPECOPYHANDEDARGUMENT).
    private bool TypeCopyHandsOverAggregateArgument(
        Expr rootExpr,
        int argumentIndex,
        TypeRef argumentType,
        TypeRef.TFun functionType,
        int remainingArguments)
    {
        if (!TypeCopyHandedArgumentEnabled
            || rootExpr is not Expr.Var routed
            || !_typeCopyRootOrigins.TryGetValue(routed.Name, out Expr? origin)
            || !IsCalleeParameterQuantifiedInScheme(origin, argumentIndex))
        {
            return false;
        }

        TypeRef resolved = Prune(argumentType);
        return IsToSpaceCopySafeType(resolved)
            && (OwnsGenericAdtArgument(resolved, functionType, remainingArguments)
                || OwnsGenericListArgument(resolved, functionType, remainingArguments));
    }

    private (int Temp, bool CopiedToSpace) PrepareGenericCallArgument(
        Expr rootExpr,
        Expr argument,
        int argumentIndex,
        TypeRef.TFun functionType,
        int remainingArguments,
        int argumentTemp,
        TypeRef argumentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (TypeCopyHandsOverAggregateArgument(rootExpr, argumentIndex, argumentType, functionType, remainingArguments))
        {
            return (EmitHandedOverFreshOrBorrowedArgument(argument, argumentTemp, Prune(argumentType), consumedRuntimeArguments), false);
        }

        if (!IsCalleeParameterQuantifiedInScheme(rootExpr, argumentIndex))
        {
            return (argumentTemp, false);
        }

        TypeRef resolved = Prune(argumentType);
        if (!IsToSpaceCopySafeType(resolved))
        {
            return (argumentTemp, false);
        }

        if (OwnsGenericStringArgument(resolved, functionType, remainingArguments)
            || OwnsGenericAdtArgument(resolved, functionType, remainingArguments)
            || OwnsGenericListArgument(resolved, functionType, remainingArguments))
        {
            return (EmitHandedOverFreshOrBorrowedArgument(argument, argumentTemp, resolved, consumedRuntimeArguments), false);
        }

        // Lent to the callee as the persistent copy was: the call borrows it, and the caller's
        // handed-over reference is released once the final result was copied out.
        if (OwnsGenericShallowAdtArgument(resolved, functionType, remainingArguments))
        {
            bool freshSource = IsFreshRuntimeArgument(argument, argumentTemp);
            int lent = EmitHandedOverGenericStringArgument(argumentTemp, resolved, consumedRuntimeArguments);
            if (freshSource)
            {
                consumedRuntimeArguments.Add(new ConsumedRuntimeArgument(
                    argumentTemp, resolved, PreserveEscapedChildren: false));
            }

            return (lent, true);
        }

        // Borrowed from a reference kept behind the result, as the persistent copy was lent.
        if (KeepsGenericArgumentBehindResult(resolved, functionType, remainingArguments))
        {
            return (EmitGenericArgumentBehindResult(argument, argumentTemp, resolved), true);
        }

        if (PassesGenericParameterPartString(argument, resolved, functionType, remainingArguments))
        {
            return (argumentTemp, false);
        }

        return CopyGenericArgumentToSpace(argument, argumentTemp, resolved, consumedRuntimeArguments);
    }

    private (int Temp, bool CopiedToSpace) CopyGenericArgumentToSpace(
        Expr argument,
        int argumentTemp,
        TypeRef resolved,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        bool freshOwnedSource = IsFreshRuntimeArgument(argument, argumentTemp);
        int copied = GenericNullaryArgumentEnabled && IsSoleNullaryConstructorType(resolved)
            ? EmitSharedNullaryArgument()
            : EmitDeepCopyToSpace(argumentTemp, resolved);
        bool converted = _preparedArgumentDeepCopied = copied != argumentTemp;
        if (converted && freshOwnedSource
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GRC_NO_TOSPACEARGUMENTREPRESENTATION")))
        {
            // The copy-safety proof covers every child. The callee receives only the
            // independent copy; the fresh source reference remains ours to release.
            consumedRuntimeArguments.Add(new ConsumedRuntimeArgument(
                argumentTemp, resolved, PreserveEscapedChildren: false, ToSpaceCopied: true));
        }

        return (copied, converted);
    }

    // A value of a sole nullary constructor (Unit) carries only its tag: the callee gets the
    // program's shared immortal cell for it, which no reset or release reclaims, instead of a
    // persistent copy per call.
    private static bool GenericNullaryArgumentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_GENERICNULLARYARG") is null;

    private int EmitSharedNullaryArgument()
    {
        int shared = NewTemp();
        Emit(new IrInst.AllocAdt(shared, Tag: 0, FieldCount: 0, RuntimeManaged: true));
        return shared;
    }

    // A persistent-region copy has no RC header, even when the source expression is
    // an owned parameter or pattern binding. Its original binding still owns its own
    // reference; no retain, adoption bit, or accessor-result RC inference transfers
    // from that binding to this different representation.
    private int ApplyToSpaceArgument(
        Expr rootExpr,
        int closureTemp,
        int argumentTemp,
        (bool NeedsResultOwnership, bool AsksArenaUnlessOwned) resultOwnership,
        bool requestsArenaResult,
        int[]? tupleResultParts,
        (KeptOwnerContract Contract, TypeRef ResultType)? keptOwners,
        ref int runtimeManagedResultFlagTemp)
    {
        CheckClosureCapturesLiveAtApplication(rootExpr, closureTemp);
        if (resultOwnership.NeedsResultOwnership)
        {
            runtimeManagedResultFlagTemp = EmitClosureReturnsRuntimeManagedFlag(closureTemp);
        }

        // A result the header reads as an arena value is asked for in the arena, so a generic stage
        // forwarding a trait method's counted result copies it there (RequestsArenaShallowUnlessOwned).
        int ownershipWordTemp = EmitArenaRequestUnlessOwnedWord(
            -1, runtimeManagedResultFlagTemp, resultOwnership.AsksArenaUnlessOwned && !requestsArenaResult && tupleResultParts is null);
        int target = NewTemp();
        if (keptOwners is { } asked)
        {
            EmitToSpaceArgumentCallAskingKeptOwners(target, closureTemp, argumentTemp, ownershipWordTemp, requestsArenaResult, tupleResultParts, asked);
            return target;
        }

        EmitClosureCall(target, closureTemp, argumentTemp, borrowsArgument: true, ownershipWordTemp,
            requestsArenaResult: requestsArenaResult, tupleResultParts: tupleResultParts);
        return target;
    }
}
