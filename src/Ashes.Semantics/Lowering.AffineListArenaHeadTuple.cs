namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A cons onto a loop's own list parameter (`(id, part) :: reversed`) is meant to build counted
    // cells, but when the parameter's element type resolves only with this argument the cell and its
    // head tuple are built in the arena. The parameter still ends up on the reference-counted heap,
    // so the back edge copies the arena cell and its head tuple, retaining the tuple's parts. The
    // duplicate a pattern owner took for that arena tuple is then released after the copy, as it is
    // for a successor the back edge was known to copy (`GRC_NO_AFFINELATEHEADTUPLE` turns this off).
    private bool ArenaSuccessorCopiedOntoAffineList(PendingTcoReset info, LateCopiedHeadTupleDuplicate duplicate)
    {
        int index = duplicate.Index;
        return Environment.GetEnvironmentVariable("GRC_NO_AFFINELATEHEADTUPLE") is null
            && !duplicate.CellHead
            && !duplicate.RecordFieldCell
            && index < info.ArgTypes.Length
            && index < info.Tco.ParamSlots.Count
            && info.Tco.ParamFacts[info.Tco.ParamSlots[index]].AffineConsList
            && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc
            && !info.PassThrough[index]
            && !info.RuntimeManagedArgResults[index]
            && Prune(info.ArgTypes[index]) is TypeRef.TList { Element: TypeRef.TTuple }
            && BackEdgeNormalizesListParameter(info.Tco, index);
    }
}
