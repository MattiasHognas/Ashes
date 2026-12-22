using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ClosureResultKeptOwnerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURERESULTKEPTOWNER") is null;

    // A function returning a closure over a part of an arena value (`match freshen(xs)([])(start)
    // with | (st, _) -> (given (u) -> ...st...)`): the closure borrows the owners the call handed
    // over with that value, and its own type says nothing of what it holds. Only owners received
    // for an arena value of a non-regular type are handed on with it; a closure's other captures
    // are owned the ordinary way.
    private bool HandsKeptOwnersOnWithClosure(TypeRef resultType, List<GeneralRcOwnedSlot> kept)
        => ClosureResultKeptOwnerEnabled
            && Prune(resultType) is TypeRef.TFun
            && kept.Exists(owned => owned.HandedOwnersOf >= 0);

    // The contract of the function the application of argument `index` calls, when that function
    // returns a closure with owners to hand on. An application that is not the call's last can ask
    // it too: the closure it returns is applied right away.
    private KeptOwnerContract? ClosureResultKeptOwnerContract(Expr rootExpr, int index)
        => ClosureResultKeptOwnerEnabled
            && KeptOwnerContractAfter(rootExpr, index + 1) is { ReturnsClosure: true } contract
            ? contract
            : null;

    // Takes the owners an application handed over with the closure it returned. The call's last
    // application is settled where the call is finished.
    private void ReceiveOwnersOfIntermediateClosure(bool isLastApplication)
    {
        if (!isLastApplication)
        {
            ReceiveKeptOwners((-1, new TypeRef.TNever()));
        }
    }
}
