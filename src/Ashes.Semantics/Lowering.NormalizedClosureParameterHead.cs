namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure parameter of a loop consed onto the loop's list is normalized first: a reference to
    // a counted closure, a counted copy of an arena one. Either is a reference of the cell's own,
    // which no slot or parameter holds, so the retain a stored parameter read otherwise takes would
    // be a second one nobody releases: each iteration left its closure, the closure's environment
    // and what that captures behind (GRC_NO_NORMALIZEDCLOSUREPARAMETERHEAD).
    private static bool NormalizedClosureParameterHeadRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDCLOSUREPARAMETERHEAD") is null;

    private readonly HashSet<(List<IrInst> Body, int Temp)> _normalizedClosureHeads = [];

    private void NoteNormalizedClosureHead(TypeRef elementType, int sourceTemp, int normalizedTemp)
    {
        if (NormalizedClosureParameterHeadRuleEnabled
            && elementType is TypeRef.TFun
            && normalizedTemp != sourceTemp)
        {
            _normalizedClosureHeads.Add((_inst, normalizedTemp));
        }
    }

    private bool IsNormalizedClosureHead(int temp) => _normalizedClosureHeads.Contains((_inst, temp));
}
