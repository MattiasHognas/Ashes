using Ashes.Frontend;

namespace Ashes.Semantics;

// A call whose last argument goes to a position the callee's scheme leaves open (`headOut(n)(w)(xs)`
// where `headOut` never looks into `xs`) prepares that argument for a generic callee and applies it
// on a path of its own, which asked the callee for nothing. A callee keeping owners for its result
// (a loop holding a reference of its own to a closure parameter it returns) hands them to a caller
// that asks and leaves them where they are otherwise: the reference was left to nobody, one
// closure for each call that went round the loop. The last application to a named function with a
// contract asks as the ordinary path does (GRC_NO_KEPTOWNERSASKEDWITHTOSPACEARGUMENT).
public sealed partial class Lowering
{
    // The contract the ordinary path would ask the callee for, when the callee is a named function
    // that has one.
    private (KeptOwnerContract Contract, TypeRef ResultType)? KeptOwnerContractAskedWithToSpaceArgument(Expr rootExpr, List<Expr> arguments, int index, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERSASKEDWITHTOSPACEARGUMENT") is not null
            || index != arguments.Count - 1
            || KeptOwnerContractAfter(rootExpr, arguments.Count) is null
            || OffersListToGenericFunction(rootExpr, arguments, resultType))
        {
            return null;
        }

        KeptOwnerContract? asked = KeptOwnerContractOf(rootExpr, arguments.Count, resultType)
            ?? UnnamedKeptOwnerContract(resultType)
            ?? UnnamedClosureHolderContract(rootExpr, resultType)
            ?? ClosureResultKeptOwnerContract(rootExpr, index);
        if (asked is null && AsksOwnersBehindUnnamedClosure(rootExpr, isLastApplication: true, resultType))
        {
            asked = ErasedKeptOwnerContract;
        }

        return asked is null ? null : (asked, resultType);
    }

    // The call itself, asking for the owners beside the closure result or in place of its parts.
    private void EmitToSpaceArgumentCallAskingKeptOwners(
        int target,
        int closureTemp,
        int argumentTemp,
        int ownershipWordTemp,
        bool requestsArenaResult,
        int[]? tupleResultParts,
        (KeptOwnerContract Contract, TypeRef ResultType) keptOwners)
    {
        (KeptOwnerContract contract, TypeRef resultType) = keptOwners;
        bool asksForClosureToo = !requestsArenaResult && tupleResultParts is not { Length: > 0 } && AsksForClosureBesideKeptOwners(resultType, tupleResultParts);
        if (asksForClosureToo)
        {
            _closureRequestIdentity = contract.Identity;
            tupleResultParts ??= [];
        }
        else if ((!requestsArenaResult || AsksOwnersBesideArenaResult(resultType)) && AsksForKeptOwnersInsteadOfParts(tupleResultParts, contract, resultType))
        {
            ownershipWordTemp = EmitKeptOwnerRequestWord(ownershipWordTemp, contract, out int cellTemp);
            _keptOwnerRequest = new KeptOwnerRequest(cellTemp, target, contract, resultType, tupleResultParts ?? []);
            tupleResultParts = null;
            _keptOwnerRequestCallTargets.GetOrCreateValue(_inst).Add(target);
        }

        EmitClosureCall(target, closureTemp, argumentTemp, borrowsArgument: true, ownershipWordTemp, requestsArenaResult: requestsArenaResult, tupleResultParts: tupleResultParts);
        if (asksForClosureToo)
        {
            NoteOwnersRequestBesideClosure(target, contract, resultType);
            _keptOwnerRequestCallTargets.GetOrCreateValue(_inst).Add(target);
        }
    }
}
