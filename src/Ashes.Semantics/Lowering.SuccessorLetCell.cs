namespace Ashes.Semantics;

/// <summary>
/// A constructor cell a <c>let</c> inside a loop's successor builds over the value it binds
/// (<c>gather(i - 1)((let names = read(i) in Two("k")(names)) :: acc)</c>, which is also what a
/// helper inlined into the loop becomes). The cell takes a reference to the bound value, and the
/// let releases its own at its end. A back edge balances the references a successor's cells took of
/// values the iteration still owns there, and this owner is gone by then: the arena cell was copied
/// onto the reference-counted heap with a second reference, and the first was released by nobody.
/// Such a cell is built on the reference-counted heap, as it is outside a loop, and owns the
/// reference it took (<c>GRC_NO_SUCCESSORLETCELL</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool SuccessorLetCellEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETCELL") is null;

    // How many ownership scopes were open when the successor being lowered was entered.
    private int _successorOwnershipScopes;

    // The references cells took of an owner whose scope opened inside the successor.
    private readonly HashSet<(object Function, int Temp)> _successorLetCellRetains = [];

    private void NoteSuccessorLetCellRetain(Ashes.Frontend.Expr argument, int borrowedTemp, int retainedTemp)
    {
        if (SuccessorLetCellEnabled
            && GeneralRcEnabled
            && retainedTemp != borrowedTemp
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, _tcoCtx)
            && argument is Ashes.Frontend.Expr.Var variable
            && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsDropped: false, PerceusPatternOwner: false } owner
            && _ownershipScopes.Take(_ownershipScopes.Count - _successorOwnershipScopes).Any(scope => scope.ContainsValue(owner)))
        {
            _ = _successorLetCellRetains.Add((TempNoteScopeKey, retainedTemp));
        }
    }

    private bool IsSuccessorLetCellRetain(int temp)
        => _successorLetCellRetains.Contains((TempNoteScopeKey, temp));
}
