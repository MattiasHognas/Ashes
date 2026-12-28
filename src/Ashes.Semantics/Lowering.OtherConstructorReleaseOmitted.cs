namespace Ashes.Semantics;

// A cell's counted copy is written constructor by constructor behind a tag switch, and each branch
// decides its releases from what this function's construction stored in the field of that index.
// For a cell built here as `ExprAdd(left)(right)` the branch of `ExprVar(Str)` read `left`, a fresh
// arena cell, as a text moved into field 0 and released it behind the copy. The tag switch never
// enters that branch for the cell, but lifetime placement reads a copy holding a release as one
// that releases the children of the arena cells it reaches, and made every arena cell the function
// built over an owned text retain it (`[ExprVar(field)]` handed to a call): a reference nothing
// released, one a round. The branch of a constructor other than the one this function built the
// cell with copies its children and releases none (GRC_NO_OTHERCONSTRUCTORRELEASEOMITTED).
public sealed partial class Lowering
{
    private bool OmitsReleaseOfAnotherConstructor(int cellTemp, ConstructorSymbol constructor)
        => RuleSwitches.OTHERCONSTRUCTORRELEASEOMITTED
            && DefinitionOf(cellTemp) is IrInst.AllocAdt built
            && built.Tag != GetConstructorTag(constructor);
}
