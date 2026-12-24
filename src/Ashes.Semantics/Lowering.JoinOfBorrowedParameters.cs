namespace Ashes.Semantics;

/// <summary>
/// A join whose every arm is a loop's counted parameter, or a part of one
/// (<c>let nx = if i % 2 == 0 then st else st in loop(i + 1)(n)(nx)(nx :: acc)</c>). The parameter
/// arms make the join reference-counted, and a join that is reference-counted on every path was
/// taken as it is: a let binding it became the owner of a reference no arm had taken and released
/// it when its scope closed, and a successor or a cell took the join's value as a reference handed
/// over. The parameter lost one reference a round and its value was freed while the list still
/// held it.
/// <para>
/// Such a join is an owned value, as a join of the parameter beside an owned value is: each arm
/// takes a reference of its own before its store (<c>GRC_NO_JOINOFBORROWEDPARAMETERS</c>), and
/// the loop releases its parameters as it does for any other value. Not a join some arm of which
/// never reaches it (a loop's exit beside its tail calls), where the exit hands the parameter out,
/// and not a join that is the loop's answer (<c>if n == 9 then best else best</c> in an exit): the
/// exit hands the caller the parameter's own reference, and a reference per arm would be one more.
/// </para>
/// </summary>
public sealed partial class Lowering
{
    // Set while the join being judged stands in the loop's tail position: its value is the answer.
    private bool _joinIsLoopAnswer;

    private T JudgedAsLoopAnswer<T>(bool inTailPosition, Func<T> judge)
    {
        _joinIsLoopAnswer = inTailPosition;
        try
        {
            return judge();
        }
        finally
        {
            _joinIsLoopAnswer = false;
        }
    }

    // A match of one arm answering the parameter (`let a = match pr(i) with | (_, x) -> st in ..`) is
    // such a join too: the let took its value for its own and released the parameter's reference.
    private static bool OneArmParameterJoinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ONEARMPARAMETERJOIN") is null;

    private bool JoinsOnlyBorrowedParameters(IReadOnlyList<JoinArm> arms)
        => Environment.GetEnvironmentVariable("GRC_NO_JOINOFBORROWEDPARAMETERS") is null
            && GeneralRcEnabled
            && !_joinIsLoopAnswer
            && arms.Count >= (OneArmParameterJoinEnabled ? 1 : 2)
            && arms.All(arm => !IsOwnershipNeutralArm(arm)
                && arm.Store is { } store
                && (IsSlotRead(store.Source) || !ValueIsBorrowedParameterEnabled)
                && !JoinsArenaValueBesideParameter(store.Source)
                && BorrowsLoopParameter(arm));

    // An arm that is a join itself, of the parameter beside an arena cell (`match x with | Fn(s, _)
    // -> Plain(s) | Plain(_) -> st`), borrows from the parameter on some paths only: retained as a
    // counted value, the arena cell was handed to the next round with a count it does not have
    // (GRC_NO_NESTEDMIXEDJOINNOTRETAINED).
    private bool JoinsArenaValueBesideParameter(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDMIXEDJOINNOTRETAINED") is null
            && IsMixedParameterJoin(temp);

    // The same join where its type gives no copy to normalize an arm with, or is not yet known: a
    // counted parameter's value is counted whatever its type, so each arm is retained as it is.
    private bool RetainArmsOfBorrowedParameterJoin(IReadOnlyList<JoinArm> arms)
    {
        if (!JoinsOnlyBorrowedParameters(arms))
        {
            return false;
        }

        foreach (JoinArm arm in arms)
        {
            ReplaceJoinArmStore(arm.Store!, source =>
            {
                int retainedTemp = NewTemp();
                bool mayBeEmpty = Prune(arm.Type) is TypeRef.TVar || MayUseEmptyListRepresentation(Prune(arm.Type));
                Emit(new IrInst.RcDup(retainedTemp, source, RuntimeManaged: true, MayBeEmpty: mayBeEmpty));
                return retainedTemp;
            });
        }

        return true;
    }
}
