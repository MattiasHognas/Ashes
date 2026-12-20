using Ashes.Frontend;

namespace Ashes.Semantics;

// A plain `let` naming a local function (`let g = pairUp in g(20)`) holds the very closure the
// function's binding holds, so a curried call through the alias applies the same chain of stages.
// The alias is registered with the function's stage entry label, so the call releases the counted
// stages it builds as a call through the function's own name does (GRC_NO_LOCALSTAGEALIAS).
public sealed partial class Lowering
{
    private bool RegisterLocalStageEntryAlias(Expr.Let let, int slot)
    {
        if (_lambdaDepth == 0
            || let.Value is not Expr.Var aliased
            || Environment.GetEnvironmentVariable("GRC_NO_LOCALSTAGEALIAS") is not null
            || Environment.GetEnvironmentVariable("GRC_NO_LOCALSTAGEENTRY") is not null
            || !TryResolveLocalStageEntryLabel(aliased, out string label))
        {
            return false;
        }

        _localStageEntryLabels[(AstSpans.GetLetNameOrDefault(let), slot)] = label;
        return true;
    }
}
