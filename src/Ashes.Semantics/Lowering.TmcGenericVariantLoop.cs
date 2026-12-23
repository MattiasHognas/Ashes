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

    // Whether the result of such a loop owns what it holds is known once its first cell has a type.
    // Asked before that, the reservation failed, the parameter was taken for reuse in place, and the
    // admission at the back edge came too late: `count(found) :: loop(n - 1)(Some(found))` left the
    // reference of every successor behind (GRC_NO_TMCVARIANTRESERVATION).
    private static bool TmcVariantReservationEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TMCVARIANTRESERVATION") is null;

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
        => tco.ResultType is { } resultType && IsOwningTmcResult(tco, resultType);

    private bool IsOwningTmcResult(TcoContext tco, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_TMCOWNINGRESULTEXIT") is null
            && tco.TmcShapePresent
            && Prune(resultType) is TypeRef.TList list
            && !ContainsUnresolvedLayoutType(list, [])
            && IsGeneralRcAdmissible(list);

    // A back edge lowered before the arms of the body meet does not know the function's result type
    // yet (`if n == 3 then known :: go(n - 1)(made) else go(n - 1)("z" :: made)`). A self call
    // lowered before it returns that very type, and the cons onto it has given it its element. The
    // parameter whose placement waited for the result type stayed in the arena for good when no
    // later back edge asked again (GRC_NO_TMCRESULTTYPEOFSELFCALL).
    private bool TmcResultOwnsWhatItHoldsBySelfCall(TcoContext tco)
        => TmcResultOwnsWhatItHolds(tco)
            || (Environment.GetEnvironmentVariable("GRC_NO_TMCRESULTTYPEOFSELFCALL") is null
                && tco.SelfCallResultType is { } resultType
                && IsOwningTmcResult(tco, resultType));

    private void NoteSelfCallResultType(TypeRef resultType)
    {
        if (_notingSelfCallArguments && _tcoCtx is { } tco)
        {
            tco.SelfCallResultType = resultType;
        }
    }
}
