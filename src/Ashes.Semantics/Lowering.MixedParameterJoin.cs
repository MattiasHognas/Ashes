namespace Ashes.Semantics;

/// <summary>
/// A join of an arena cell and a loop parameter (<c>if n == 9 then z else best</c>, <c>z</c> a
/// cell of a type with a function field its <c>let</c> bound) borrows from the parameter, and an
/// arm borrowing from one was taken for a reference-counted value. An enclosing exit such an arm
/// alone reaches was judged reference counted as a whole: the scopes around it gave their arena
/// back under the cell, and the loop answered it all the same. A join of a type no counted copy is
/// made of where it joins is noted when an arm puts an arena value into it, and is then neither
/// counted nor owned (<c>GRC_NO_MIXEDPARAMETERJOIN</c>).
/// </summary>
public sealed partial class Lowering
{
    private readonly Dictionary<List<IrInst>, HashSet<int>> _mixedParameterJoinTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void NoteMixedParameterJoin(int resultTemp, IReadOnlyList<JoinArm> arms)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_MIXEDPARAMETERJOIN") is null
            && arms.Any(arm => !IsOwnershipNeutralArm(arm) && BorrowsLoopParameter(arm))
            && arms.Any(MayPutArenaValueIntoJoin))
        {
            AddMixedParameterJoin(resultTemp);
        }
    }

    // An empty list and a nullary constructor are no arena values: nothing takes them back.
    private bool MayPutArenaValueIntoJoin(JoinArm arm)
        => !IsOwnershipNeutralArm(arm)
            && !IsReferenceCountedJoinArm(arm)
            && !(arm.Body is { } nil && IsEmptyListLiteral(nil))
            && !IsImmortalNullaryArm(arm);

    private void AddMixedParameterJoin(int temp)
    {
        if (!_mixedParameterJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps))
        {
            temps = [];
            _mixedParameterJoinTempsByBody[_inst] = temps;
        }

        temps.Add(temp);
    }

    private bool IsMixedParameterJoin(int temp)
        => _mixedParameterJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps)
            && temps.Contains(temp)
            && !IsNormalizedJoinTemp(temp);
}
