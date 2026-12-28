using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// An arena cell built as a call's argument around a loop parameter (`reachOf(Context(registry =
/// registry, depth = 0))(i)`) holds the reference its constructor retained, and when the callee's
/// result cannot reach the argument no call argument frame collects it: the frame collects only for
/// an argument the result may keep. Nothing releases an arena cell, so that reference was never
/// released. Such a cell's retains are released right after the call when the result provably holds
/// nothing of the argument: a scalar result, or a callee whose complete, unpoisoned summary leaves
/// the parameter out of the result's reach (GRC_NO_UNREACHEDARGUMENTCELLRETAIN). A result that holds
/// references of its own (a runtime-managed result, a general reference-counted type) owes the dead
/// cell nothing either, whatever the summary proves, as for the retains the call's frame collects
/// (GRC_NO_UNREACHEDARGUMENTCELLRETAINBEHINDOWNEDRESULT).
/// </summary>
public sealed partial class Lowering
{
    private static bool UnreachedArgumentCellRetainRuleEnabled =>
        RuleSwitches.UNREACHEDARGUMENTCELLRETAIN;

    // After an argument the callee's result is not known to keep was lowered: its arena cell's
    // unbalanced retains go to the call's frame, with whether the callee's summary proves the result
    // cannot reach the argument.
    private void NoteUnreachedArgumentCellRetains(Expr rootExpr, int argumentIndex, int argumentTemp, bool transfersChildren)
    {
        if (!UnreachedArgumentCellRetainRuleEnabled
            || transfersChildren
            || _callArgumentRetainFrame is not { } frame
            || !ReferenceEquals(frame.Body, _inst)
            || !_arenaCellRetains.Remove((TempNoteScopeKey, argumentTemp), out List<(int Temp, TypeRef Type)>? retains))
        {
            return;
        }

        bool proven = GetOwnershipSummaryForCallRoot(rootExpr) is { ResultPoisoned: false } summary
            && argumentIndex >= 0
            && argumentIndex < summary.Parameters.Count
            && !summary.ResultReaches(summary.Parameters[argumentIndex]);
        frame.UnreachedArgumentCellRetains.Add((retains, proven));
    }

    // Once the call is done: the retains of each such argument cell are released when the result is
    // a scalar, the summary proved it cannot reach the argument, or the result holds references of
    // its own; otherwise they are kept.
    private void ReleaseUnreachedArgumentCellRetains(CallArgumentRetainFrame frame, (int Temp, TypeRef Type)? result)
    {
        if (result is not { } finished || frame.UnreachedArgumentCellRetains.Count == 0 || !ReferenceEquals(frame.Body, _inst))
        {
            return;
        }

        bool scalarResult = Prune(finished.Type) is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune;
        bool ownedResult = RuleSwitches.UNREACHEDARGUMENTCELLRETAINBEHINDOWNEDRESULT && (IsRuntimeManagedResultTemp(finished.Temp) || IsGeneralRcValueType(Prune(finished.Type)));
        foreach ((List<(int Temp, TypeRef Type)> retains, bool proven) in frame.UnreachedArgumentCellRetains)
        {
            if (scalarResult || proven || ownedResult)
            {
                EmitRealRetainReleases(retains, "unreached_argument_cell_retain_absent");
            }
        }
    }
}
