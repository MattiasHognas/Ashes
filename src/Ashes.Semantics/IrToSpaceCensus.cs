namespace Ashes.Semantics;

/// <summary>
/// Counts the instructions that allocate in the persistent collection region (the to-space node
/// region and the blob region), which nothing reclaims. A function that builds to-space cells
/// (an in-place reuse specialization body) is counted apart: those cells are the region's remaining
/// intended user, while every other instruction is a generic-argument copy with a replacement.
/// </summary>
public static class IrToSpaceCensus
{
    /// <summary>The count of persistent-region instructions in a program.</summary>
    /// <param name="Total">Every persistent-region instruction in the program.</param>
    /// <param name="InSpecializationBodies">Those inside functions that build to-space cells.</param>
    public readonly record struct Counts(int Total, int InSpecializationBodies)
    {
        /// <summary>Instructions outside the functions that build to-space cells.</summary>
        public int OutsideSpecializationBodies => Total - InSpecializationBodies;
    }

    /// <summary>Counts the persistent-region instructions of every function in the program.</summary>
    public static Counts Count(IrProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        int total = 0;
        int inSpecialization = 0;
        foreach (IrFunction function in AllFunctions(program))
        {
            int count = 0;
            bool buildsCells = false;
            foreach (IrInst instruction in function.Instructions)
            {
                if (IsToSpaceInstruction(instruction))
                {
                    count++;
                    buildsCells |= instruction is not IrInst.CopyOutArenaToSpace;
                }
            }

            total += count;
            if (buildsCells)
            {
                inSpecialization += count;
            }
        }

        return new Counts(total, inSpecialization);
    }

    /// <summary>True for an instruction that allocates in the persistent collection region.</summary>
    public static bool IsToSpaceInstruction(IrInst instruction)
        => instruction is IrInst.CopyOutArenaToSpace
            or IrInst.AllocAdtToSpace
            or IrInst.CopyStringIntoOrFresh
            or IrInst.CopyFixedIntoOrFresh;

    private static IEnumerable<IrFunction> AllFunctions(IrProgram program)
    {
        yield return program.EntryFunction;
        foreach (IrFunction function in program.Functions)
        {
            yield return function;
        }
    }
}
