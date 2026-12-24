namespace Ashes.Semantics;

/// <summary>
/// A join every arm of which is a value it just produced or one that holds no reference: nil, or the
/// immortal counted cell of a nullary constructor (<c>if i == 0 then Two(tx(i), xs) else Zero</c>,
/// <c>| _ -> Zero</c> beside an arm building a cell). The join's value is fresh and nobody else's, so
/// the read that consumes it, an arena list cell keeping it among them, releases it as it does the
/// value of a join all of whose arms are newly produced. The nullary arm made the join count as a
/// borrowed one: <c>loop(i + 1)([kind(i)])</c> left each round's value behind
/// (<c>GRC_NO_NULLARYBESIDENEWLYPRODUCED</c>).
/// </summary>
public sealed partial class Lowering
{
    private bool NullaryBesideNewlyProducedArms(IReadOnlyList<JoinArm> arms)
    {
        if (!GeneralRcEnabled || Environment.GetEnvironmentVariable("GRC_NO_NULLARYBESIDENEWLYPRODUCED") is not null)
        {
            return false;
        }

        List<JoinArm> reaching = [.. arms.Where(arm => !IsOwnershipNeutralArm(arm))];
        return reaching.Any(IsNewlyProducedArm)
            && reaching.All(arm => IsNewlyProducedArm(arm)
                || IsImmortalNullaryArm(arm)
                || (arm.Body is { } nil && IsEmptyListLiteral(nil)));
    }

    private bool IsNewlyProducedArm(JoinArm arm)
        => arm.Store is { } store && IsNewlyProducedRcTemp(store.Source) && !BorrowsLoopParameter(arm);
}
