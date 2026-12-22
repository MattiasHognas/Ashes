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

    // The cells of a tail-modulo-cons loop whose result is a list of a type the contract admits
    // whole (no type variable, every closure in it admitted to counted data) own every part of the
    // parameter they hold: a counted cell holds its own reference to each child, and an arena
    // cell's child read out of the counted parameter is a reference retained for that cell. The
    // parameter's release at the exit then frees nothing the result still reads, so it is placed on
    // the reference-counted heap even when the result reaches it
    // (`(slot, reaches) :: loop(rest)(Some(reaches))` with `reaches` a part of the parameter on
    // later iterations). Left in the arena, each successor `Some(reaches)` holds a reference nobody
    // releases (GRC_NO_TMCOWNINGRESULTEXIT).
    private bool TmcResultOwnsWhatItHolds(TcoContext tco)
        => Environment.GetEnvironmentVariable("GRC_NO_TMCOWNINGRESULTEXIT") is null
            && tco.TmcShapePresent
            && tco.ResultType is { } resultType
            && Prune(resultType) is TypeRef.TList list
            && !ContainsUnresolvedLayoutType(list, [])
            && IsGeneralRcAdmissible(list);
}
