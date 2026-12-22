using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop exit returning a tuple of its parameters as they are (`then (a, b)`), a closure
    // parameter among them: the tuple is a reference-counted one when every element is a part a
    // runtime-managed tuple owns (a closure of a function type admitted to reference-counted data
    // included), so the exit hands on each closure with a reference of its own and the loop's
    // counted slots are released behind the tuple.
    private bool IsOwnedTupleOfParametersHolding(TcoContext tco, Expr exit, string name)
    {
        if (!ClosureTupleElementEnabled
            || exit is not Expr.TupleLit tuple
            || !tuple.Elements.Any(element => IsNamed(element, name)))
        {
            return false;
        }

        foreach (Expr element in tuple.Elements)
        {
            if (element is not Expr.Var { Name: var elementName }
                || tco.ParamNames.IndexOf(elementName) is not (>= 0 and var ordinal)
                || !tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type)
                || ContainsUnresolvedLayoutType(Prune(type), [])
                || !(CanArenaReset(Prune(type)) || IsRuntimeOwnedTupleElementLayout(type, [])))
            {
                return false;
            }
        }

        return true;
    }

    // The exit's arena tuple took a reference to each counted closure it holds (the exit hands the
    // slot's closure on), and the copy onto the reference-counted heap takes one of its own, so the
    // arena tuple's retain is withdrawn: each closure moves into the copy, and the loop's slot
    // releases its own reference behind it. A tuple built on several arms keeps its retains
    // (GRC_NO_EXITTUPLECLOSUREMOVE).
    private void WithdrawClosureRetainsOfCopiedExitTuple(int bodyTemp, TypeRef resultType)
    {
        if (!ClosureTupleElementEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_EXITTUPLECLOSUREMOVE") is not null
            || Prune(resultType) is not TypeRef.TTuple tuple
            || ExitTupleArenaCell(bodyTemp) is var cell && cell < 0)
        {
            return;
        }

        foreach (IrInst.StoreMemOffset store in _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cell).ToList())
        {
            if (store.OffsetBytes % 8 != 0
                || store.OffsetBytes / 8 >= tuple.Elements.Count
                || Prune(tuple.Elements[store.OffsetBytes / 8]) is not TypeRef.TFun)
            {
                continue;
            }

            int index = FindLastInstruction(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == store.Source);
            if (index >= 0 && _inst[index] is IrInst.RcDup { RuntimeManaged: true } duplicate && TempUseCount(store.Source, index) == 1)
            {
                _inst[index] = duplicate with { RuntimeManaged = false, MayBeEmpty = false };
            }
        }
    }

    // The one arena tuple every reachable store of the exit's join slot holds; a store following a
    // jump back to the loop's head (a self call's dead result) is never reached.
    private int ExitTupleArenaCell(int bodyTemp)
    {
        IrInst? definition = DefinitionOf(bodyTemp);
        if (definition is IrInst.Alloc { RuntimeManaged: false })
        {
            return bodyTemp;
        }

        if (definition is not IrInst.LoadLocal load)
        {
            return -1;
        }

        int cell = -1;
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is not IrInst.StoreLocal store || store.Slot != load.Slot || IsUnreachableInstruction(index))
            {
                continue;
            }

            if (DefinitionOf(store.Source) is not IrInst.Alloc { RuntimeManaged: false } || cell >= 0)
            {
                return -1;
            }

            cell = store.Source;
        }

        return cell;
    }

    private bool IsUnreachableInstruction(int index)
    {
        for (int previous = index - 1; previous >= 0; previous--)
        {
            switch (_inst[previous])
            {
                case IrInst.Label:
                    return false;
                case IrInst.Jump or IrInst.Return:
                    return true;
            }
        }

        return false;
    }
}
