namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The first placement of a loop's parameters takes every argument of a call to flow into its
    // result. That only ever keeps more parameters in the arena, but for strings: positions the flow
    // links are counted together (CountedStringPositions), and `path |> rel(root) |> f(1)(rest)(path)`
    // counted `path` for the sake of the position its call's result goes to, though `rel` builds a
    // new string. The first self-call saw that and moved the parameter back to the arena, after reads
    // ahead of it had been lowered as counted. A retain of an arena string does nothing, since it
    // carries an immortal header, but a value taken for counted is also stored in a counted cell
    // without the copy an arena string needs. The flow the body admits is known before the body is
    // lowered, so the placements it does not support are withdrawn here
    // (GRC_NO_SETTLEDSTRINGPLACEMENT). A closure position waits for its successors instead
    // (IsEarlyPlacedClosurePosition).
    private void WithdrawPlacementsTheBodysFlowBlocks(IReadOnlyDictionary<string, Binding> scope, TcoContext tco)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SETTLEDSTRINGPLACEMENT") is not null)
        {
            return;
        }

        TypeRef?[] types = ResolveTcoParamTypes(scope, tco);
        bool withdrawn = true;
        while (withdrawn)
        {
            withdrawn = false;
            TcoPlacementInputs inputs = BuildTcoPlacementInputs(tco, types, includeFreshClosures: true, applyReuseRestrictions: false);
            for (int ordinal = 0; ordinal < inputs.RequestedRuntime.Length; ordinal++)
            {
                if (tco.IsRuntimeManagedSlot(tco.ParamSlots[ordinal])
                    && types[ordinal] is { } type
                    && Prune(type) is not TypeRef.TFun
                    && FindBlockingSiblingForCandidate(tco, types, inputs.RequestedRuntime, ordinal) is not null)
                {
                    ApplyTcoPlacementDecision(tco, types, inputs, ordinal, TcoPlacementResolutionPoint.ProvisionalLoopEntry);
                    withdrawn = true;
                    break;
                }
            }
        }
    }
}
