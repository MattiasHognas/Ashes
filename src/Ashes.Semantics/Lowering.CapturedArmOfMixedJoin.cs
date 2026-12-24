namespace Ashes.Semantics;

// An arm answering a value the function's environment holds (`let recursive inner j a = if j == 2 then
// a else inner(j + 1)(if j == 0 then q else a)`, `q` a counted tuple of the scope around it) takes a
// reference for the join. Beside an arm that owns nothing, in a type still open where the arms join (`q`
// holds an empty list whose element only the call of `inner` settles), the arms are not normalized and
// the join is no owned value: nobody released that reference, and the tuple with its parts was left
// behind each round. The environment holds the value for as long as the function runs, as it holds
// one the function answers without a reference, so the arm answers it borrowed
// (GRC_NO_CAPTUREDARMOFMIXEDJOIN).
public sealed partial class Lowering
{
    private void BorrowCapturedArmsOfMixedJoin(int resultTemp, IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDARMOFMIXEDJOIN") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || IsRuntimeManagedResultTemp(resultTemp)
            || !ContainsUnresolvedLayoutType(Prune(resultType), []))
        {
            return;
        }

        List<JoinArm> reaching = [.. arms.Where(arm => !IsOwnershipNeutralArm(arm))];
        if (reaching.TrueForAll(IsReferenceCountedJoinArm))
        {
            return;
        }

        foreach (JoinArm arm in reaching)
        {
            if (arm.Store is { } store
                && DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true } retain
                && UseCountOfTemp(store.Source) == 1
                && IsReadOfEnvironment(retain.SourceTemp))
            {
                TurnOwnerDuplicateIntoBorrow(_inst.IndexOf(retain), retain);
            }
        }
    }

    private bool IsReadOfEnvironment(int temp)
        => DefinitionOf(temp) switch
        {
            IrInst.LoadEnv => true,
            IrInst.Borrow borrow => DefinitionOf(borrow.SourceTemp) is IrInst.LoadEnv,
            _ => false,
        };
}
