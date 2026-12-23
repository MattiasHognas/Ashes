using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A loop successor chosen between the loop's own parameters (`rep(if n % 2 == 0 then value else
/// other)(value)(n - 1)`). Each arm reads a parameter without taking a reference, so the join is
/// the parameter's value and nothing more, as a parameter handed on by name is. The back edge
/// releases every counted parameter once its successors are taken, so such a successor takes a
/// reference first; without it the next iteration read a string already released
/// (GRC_NO_PARAMETERCHOICESUCCESSOR).
/// </summary>
public sealed partial class Lowering
{
    private static bool ParameterChoiceSuccessorEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_PARAMETERCHOICESUCCESSOR") is null;

    // Whether a self call's argument is one of the loop's parameters without a reference of its own.
    private bool SuccessorIsLoopParameter(Expr argument, int argumentTemp, TcoContext tco)
        => argument is Expr.Var variable
            ? Lookup(variable.Name) is Binding.Local local && tco.ParamSlots.Contains(local.Slot)
            : IsUnretainedChoiceOfLoopParameters(argumentTemp, tco);

    // Whether every value the temp can be is one of the loop's parameters as it was read. An arm that
    // took a reference, or built a value, makes the join own its value on that arm.
    private bool IsUnretainedChoiceOfLoopParameters(int temp, TcoContext tco, int depth = 0)
    {
        if (!ParameterChoiceSuccessorEnabled || depth > 32)
        {
            return false;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.Borrow borrow:
                return IsUnretainedChoiceOfLoopParameters(borrow.SourceTemp, tco, depth + 1);
            case IrInst.LoadLocal load when tco.ParamSlots.Contains(load.Slot):
                return true;
            case IrInst.LoadLocal load:
                List<int> sources = [.. _inst.OfType<IrInst.StoreLocal>()
                    .Where(store => store.Slot == load.Slot && DefinitionOf(store.Source) is not IrInst.LoadConstInt { Value: 0 })
                    .Select(store => store.Source)];
                return sources.Count > 0 && sources.TrueForAll(source => IsUnretainedChoiceOfLoopParameters(source, tco, depth + 1));
            default:
                return false;
        }
    }
}
