using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// Whether an expression's value is a variable bound outside it, a loop's counted parameter above
/// all, under whatever form it is written: the name, or the body of a let chain, nested or not
/// (<c>let x = f(i) in st</c>). The variable's owner holds the one reference there is and the
/// expression's value borrows it. Two forms are values of their own instead: a chain that ends
/// in a name one of its own lets bound (<c>let a = st in a</c>), whose closing scope copies the
/// result out, and an <c>if</c> or <c>match</c>, where a join of parameters takes a reference per
/// arm (Lowering.JoinOfBorrowedParameters.cs), which is why that rule passes over an arm whose
/// value is no read of a slot.
/// <para>
/// A plain name was read as the parameter and a let chain was not: its value came out as a counted
/// value with no owner named, a let binding it took it for its own and released it when its scope
/// closed, and a cell took it as handed over. The parameter lost a reference each round. The value
/// of such a chain is now marked borrowed where the chain ends, and the readers that name the
/// owner an aggregate's child reads see through the chain
/// (<c>GRC_NO_VALUEISBORROWEDPARAMETER</c>).
/// </para>
/// </summary>
public sealed partial class Lowering
{
    private static bool ValueIsBorrowedParameterEnabled
        => RuleSwitches.VALUEISBORROWEDPARAMETER;

    // The variable, bound outside the expression, that the expression's value is; null when the
    // value is one of its own. A chain that ends in a name one of its own lets bound is such a
    // value: the scope that closes over the alias copies its result out.
    private Expr.Var? VariableTheValueIs(Expr expression)
    {
        Expr result = expression;
        HashSet<string>? bound = null;
        while (result is Expr.Let let)
        {
            _ = (bound ??= new HashSet<string>(StringComparer.Ordinal)).Add(let.Name);
            result = let.Body;
        }

        return ThroughTextReadAsBytes(result) is Expr.Var variable && bound?.Contains(variable.Name) != true ? variable : null;
    }

    // Whether the temp is a read of a slot, not a value some instruction made.
    private bool IsSlotRead(int temp)
        => DefinitionOf(temp) is IrInst.LoadLocal or IrInst.Borrow;

    // The name of the variable a let chain's value is, or a text read as bytes; null for any other
    // expression, a plain name included.
    private string? VariableBehindLetChain(Expr expression)
        => ValueIsBorrowedParameterEnabled
            && GeneralRcEnabled
            && expression is (Expr.Let or Expr.Call)
            && VariableTheValueIs(expression) is { } variable
            && Lookup(variable.Name) is not null
                ? variable.Name
                : null;

    // Where a let chain ends: a counted value that is a variable bound outside the chain borrows
    // from that variable's owner.
    private (int Temp, TypeRef Type) MarkValueThatIsBorrowedVariable(Expr expression, (int Temp, TypeRef Type) result)
    {
        if (VariableBehindLetChain(expression) is not null && IsRuntimeManagedResultTemp(result.Temp) && IsSlotRead(result.Temp) && !IsGuardedScopeCopyRead(result.Temp))
        {
            MarkRuntimeManagedTemp(result.Temp, type: result.Type, ownership: LoweredTempOwnershipKind.Borrowed);
        }

        return result;
    }

    // Whether the temp reads the slot a scope's copied-out result goes through in a program with
    // capabilities: the slot holds the counted copy unless a post is pending, so the read is the
    // value the copy made, with a reference of its own, as the copy's temp is in a program without
    // capabilities (GRC_NO_GUARDEDSCOPECOPYISOWNVALUE).
    private bool IsGuardedScopeCopyRead(int temp)
    {
        if (!RuleSwitches.GUARDEDSCOPECOPYISOWNVALUE
            || CapabilityGlobalCount == 0
            || DefinitionOf(temp) is not IrInst.LoadLocal { Slot: int slot })
        {
            return false;
        }

        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreLocal store
                && store.Slot == slot
                && DefinitionOf(store.Source) is IrInst.IRuntimeManagedDestinationResult { RuntimeManaged: true })
            {
                return true;
            }
        }

        return false;
    }
}
