namespace Ashes.Semantics;

/// <summary>
/// A join of a type with a function field, one arm owning its cell and the other a value a loop
/// parameter owns (<c>let x = if c then own(i) else r in loop(r)(x :: acc)</c>). Both arms are
/// counted, so the join was taken as one the let owns, and each iteration returning <c>r</c>
/// released a reference the parameter held. The normalization that retains the borrowing arm asks
/// for a type a counted copy exists for, which this one has not; with every arm counted no copy is
/// needed, so the borrowing arm is retained and the join owns its value on every path
/// (<c>GRC_NO_BORROWEDARMOFCOUNTEDJOIN</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool BorrowedArmOfCountedJoinEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_BORROWEDARMOFCOUNTEDJOIN") is null;

    // An arm that only calls the loop again, behind lets (`if i == 0 then st else let q = Bx(mk(i)) in
    // go(..)(q)`), never reaches the join, though its value is read back through the lets as an owned
    // one. The exit beside it is the join's only value and stays the parameter's own: the reference
    // taken for it was released by nobody, since the function's answer took one more, behind a join
    // with an exit of another branch (GRC_NO_LOOPINGARMBESIDEBORROWEDARM).
    private bool RetainBorrowedArmsOfCountedJoin(IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        List<JoinArm> reaching = Environment.GetEnvironmentVariable("GRC_NO_LOOPINGARMBESIDEBORROWEDARM") is null
            ? [.. arms.Where(ReachesJoin)]
            : [.. arms];
        if (!BorrowedArmOfCountedJoinEnabled
            || reaching.Count < 2
            || reaching.Any(arm => arm.Store is null)
            || !reaching.All(IsReferenceCountedJoinArm)
            || !OwnedArmBesideBorrowedParameter(reaching)
            || !(RequestsClosureHolderResult(resultType) || IsClosureHolderThroughAggregate(resultType)))
        {
            return false;
        }

        foreach (JoinArm arm in reaching)
        {
            if (!IsOwnedJoinArm(arm))
            {
                ReplaceJoinArmStore(arm.Store!, source =>
                {
                    int retainedTemp = NewTemp();
                    Emit(new IrInst.RcDup(retainedTemp, source, RuntimeManaged: true));
                    return retainedTemp;
                });
            }
        }

        return true;
    }

    // The functions may stand in a list or a tuple in the type (`Box(List(Unit -> Str))`, `loop(i +
    // 1)(if c then st else Box([made(i)]))`): no result of the type is asked for whole, but the arms
    // are as counted. The arm answering the parameter took no reference, and the back edge released
    // the parameter's old value, which was the new one (GRC_NO_BORROWEDARMOFAGGREGATEHOLDERJOIN).
    private bool IsClosureHolderThroughAggregate(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDARMOFAGGREGATEHOLDERJOIN") is null
            && GeneralRcEnabled
            && !_inCoroutineBody
            && Prune(type) is TypeRef.TNamedType named
            && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            && !IsGeneralRcValueType(named)
            && !ContainsUnresolvedLayoutType(named, []);
}
