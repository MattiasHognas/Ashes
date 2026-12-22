namespace Ashes.Semantics;

// A curried call's intermediate stages are released once the final result is settled. When the
// callee is a dictionary entry, a result that holds a closure in one of its parts (`Some(f)`,
// `(f, n)`) may hold an arena closure a stage built by applying a constrained function's evidence
// over that stage's own captures, borrowed: releasing the stage freed what the closure reads. Such a
// result keeps its stages, as a function result already does (GRC_NO_STAGERELEASECLOSURERESULT).
public sealed partial class Lowering
{
    private bool StageReleaseKeptForClosureResult(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_STAGERELEASECLOSURERESULT") is null
            && Prune(resultType) is not TypeRef.TFun
            && ResultTypeMayHoldClosure(resultType, new HashSet<string>(StringComparer.Ordinal));
}
