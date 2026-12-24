namespace Ashes.Semantics;

// The copy of a constrained function made for one primitive operator type (`acc + show(Some(v))` at
// `Str`) shares the flag of the in-place reuse specialization, but rewrites no accumulator: nothing it
// builds has to outlive its caller's resets. Its fresh constructor cells are placed as those of any
// other function. In the persistent region they were never reclaimed, and the reference such a cell
// took to a matched part was released by nobody, since the lifetime placement knows the owner of an
// arena cell's fields and of a counted cell's, not of a persistent one's. A copy made while a reuse
// specialization is being lowered keeps the region: its result may become a node of the structure
// (GRC_NO_OPERATORCOPYORDINARYCELLS).
public sealed partial class Lowering
{
    private static bool OperatorCopyOrdinaryCellsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OPERATORCOPYORDINARYCELLS") is null;

    private bool FreshCellsBelongInPersistentRegion =>
        _inSpecialization
        && !(_inTraitOperatorSpecialization && _specFreshInputNames is null && OperatorCopyOrdinaryCellsEnabled);
}
