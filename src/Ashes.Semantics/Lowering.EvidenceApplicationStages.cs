namespace Ashes.Semantics;

// A function constrained over several variables (`pairUp2 x y = (x + x, y + y, tag)`) is applied to
// its evidence a dictionary at a time, and every application but the last builds a counted closure
// only the next one reads. Where the last application is asked for its closure whole, the earlier
// ones are asked too, and released once the last reports it handed over: a closure handed over is a
// copy owning every capture, so it reads nothing of the stage it was built by. With either mask
// clear nothing is released (GRC_NO_EVIDENCEAPPLICATIONSTAGES).
public sealed partial class Lowering
{
    private static bool EvidenceApplicationStagesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCEAPPLICATIONSTAGES") is null;

    private bool ReleasesEvidenceApplicationStages(int evidenceCount, bool requestLastHandOver)
        => EvidenceApplicationStagesEnabled
            && requestLastHandOver
            && evidenceCount > 1
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && !_inCoroutineBody;

    // An aggregate's element applied to several dictionaries is asked for whole, so its stages are
    // released behind it; the aggregate takes the closure handed over as it took the one returned.
    private bool RequestsElementEvidenceHandOver(int evidenceCount, TypeRef resultType)
        => RequestsStaticEvidenceResultHandOver(resultType) && ReleasesEvidenceApplicationStages(evidenceCount, requestLastHandOver: true);
}
