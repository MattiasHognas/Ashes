namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool TmcGenericVariantLoopRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TMCGENERICVARIANTLOOP") is null;

    // A changing generic variant parameter of a tail-modulo-cons loop
    // (`(slot, count(reaches)) :: loop(rest)(Some(reaches))`) is placed on the reference-counted heap
    // like that of an ordinary loop when the loop's result provably never reaches it: the cells the
    // loop produces then hold nothing the parameter's release at the exit could free. Its self calls
    // sit inside a cons and have no structural shape, so the static facts' verdict that some self
    // call changes it stands in for one. Left in the arena, the successor `Some(reaches)` is an arena
    // cell that can never own the reference it is handed, and the iteration's owned value it holds
    // is never released.
    private static bool TmcGenericVariantResultNeverReaches(FunctionOwnershipSummary summary, string parameter)
        => !summary.ResultPoisoned
            && summary.ResultReachFacts.ReachEnumerated
            && !summary.ResultReaches(parameter);
}
