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
/// never reaches it (a loop's exit beside its tail calls), where the exit hands the parameter out.
/// </para>
/// </summary>
public sealed partial class Lowering
{
    private bool JoinsOnlyBorrowedParameters(IReadOnlyList<JoinArm> arms)
        => Environment.GetEnvironmentVariable("GRC_NO_JOINOFBORROWEDPARAMETERS") is null
            && GeneralRcEnabled
            && arms.Count >= 2
            && arms.All(arm => !IsOwnershipNeutralArm(arm)
                && arm.Store is not null
                && BorrowsLoopParameter(arm));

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
                Emit(new IrInst.RcDup(retainedTemp, source, RuntimeManaged: true));
                return retainedTemp;
            });
        }

        return true;
    }
}
