namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool NonRegularLoopSuccessorCellRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NONREGULARLOOPARENACELL") is null;

    // A loop handling a value of a non-regular type gives none of its parameters a
    // reference-counted placement (FunctionHandlesNonRegularValue): each stays the caller's value.
    // A counted cell consed onto its list parameter would make that parameter a counted list with
    // no owner, which an arena result holding it never releases: the successor cells stay in the
    // arena, like the parameter they extend.
    private bool KeepsSuccessorCellsUnderNonRegularResult(TcoContext tco)
        => NonRegularLoopSuccessorCellRuleEnabled && FunctionHandlesNonRegularValue(tco);
}
