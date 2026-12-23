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

    // The same exit tuple in a loop holding no owned value at its exit (`then (acc, last)`, `last`
    // the counted closure a constrained function's evidence application made): the arena tuple took
    // a reference to the closure, and the caller, copying an arena result onto the counted heap,
    // took one of its own, so the tuple's was never released. The tuple is copied onto the counted
    // heap at the return instead, its retains withdrawn, and the caller owns the copy
    // (GRC_NO_CLOSUREPARAMETEREXITTUPLE).
    private bool MovesClosureParametersIntoExitTuple(int bodyTemp, TypeRef resultType)
    {
        if (!ClosureTupleElementEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_CLOSUREPARAMETEREXITTUPLE") is not null
            || _borrowedResultLoop is not { Body: { } body } tco
            || resultType is not TypeRef.TTuple tuple
            || !TupleHoldsClosure(tuple)
            || IsRuntimeManagedResultTemp(bodyTemp)
            || ContainsUnresolvedLayoutType(tuple, [])
            || !CanRuntimeManageOwnedTupleType(tuple)
            || ExitTupleArenaCell(bodyTemp) < 0)
        {
            return false;
        }

        List<Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        return exits.Count > 0
            && exits.All(exit => exit is Expr.TupleLit literal
                && literal.Elements.Any(element => element is Expr.Var { Name: var name } && IsOwnedTupleOfParametersHolding(tco, exit, name)));
    }

    // The exit's arena tuple took a reference to each counted closure it holds (the exit hands the
    // slot's closure on), and the copy onto the reference-counted heap takes one of its own, so the
    // arena tuple's retain is withdrawn: each closure moves into the copy, and the loop's slot
    // releases its own reference behind it (GRC_NO_EXITTUPLECLOSUREMOVE). A loop with several exits
    // (`if n == 0 then (a, b) else if n == 1 then (b, a) else ..`) returns one of as many tuples, and
    // the copy is made of whichever it is, so the retains of each are withdrawn when nothing but
    // such a tuple can be the result (GRC_NO_EXITTUPLESCLOSUREMOVE).
    // `besideCounted`, when given, is the arena tuples among exits of which another is counted.
    private void WithdrawClosureRetainsOfCopiedExitTuple(int bodyTemp, TypeRef resultType, List<int>? besideCounted)
    {
        if (!ClosureTupleElementEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_EXITTUPLECLOSUREMOVE") is not null
            || Prune(resultType) is not TypeRef.TTuple tuple)
        {
            return;
        }

        if (ExitTupleArenaCell(bodyTemp) is >= 0 and var only)
        {
            WithdrawClosureRetainsOfExitCell(only, tuple, heldSlots: null);
        }
        else if (_borrowedResultLoop is { } loop
            && Environment.GetEnvironmentVariable("GRC_NO_EXITTUPLESCLOSUREMOVE") is null
            && (besideCounted ?? ArenaCellsOfResult(bodyTemp)) is { } cells)
        {
            HashSet<int> parameterSlots = [.. loop.ParamSlots];
            cells.ForEach(cell => WithdrawClosureRetainsOfExitCell(cell, tuple, parameterSlots));
        }
    }

    // A closure an exit matched out of a parameter (`match m with | Some(f) -> (f, b)`): its
    // duplicate is a retain only when the parameter is a counted one, which the loop releases behind
    // the copy, so the closure is alive until then though the arm gave up its own reference
    // (GRC_NO_EXITTUPLESMATCHEDMOVE).
    private bool IsMatchedOutOfLoopParameter(int storedTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_EXITTUPLESMATCHEDMOVE") is null
            && IsWithdrawablePatternOwnerDuplicate(storedTemp);

    // With `heldSlots`, only a retain of a value read from one of them or matched out of one: a
    // parameter is released behind the copy, any other value an arm bound may be released where the
    // arm ends.
    private void WithdrawClosureRetainsOfExitCell(int cell, TypeRef.TTuple tuple, HashSet<int>? heldSlots)
    {
        foreach (IrInst.StoreMemOffset store in _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cell).ToList())
        {
            if (store.OffsetBytes % 8 != 0
                || store.OffsetBytes / 8 >= tuple.Elements.Count
                || Prune(tuple.Elements[store.OffsetBytes / 8]) is not TypeRef.TFun)
            {
                continue;
            }

            int index = FindLastInstruction(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == store.Source);
            if (index >= 0 && _inst[index] is IrInst.RcDup { RuntimeManaged: true } duplicate && TempUseCount(store.Source, index) == 1
                && (heldSlots is null || ReadsLoopParameter(duplicate.SourceTemp, heldSlots) || IsMatchedOutOfLoopParameter(store.Source)))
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
            if (_inst[index] is not IrInst.StoreLocal store
                || store.Slot != load.Slot
                || IsUnreachableInstruction(index)
                || IsDeadJoinRead(store.Source, 0))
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

    // A read of a join slot no reachable store fills with a tuple: the join of a match whose every
    // arm is a self call jumping back to the loop's head (`match ap(k) with | (v, t) -> loop(..)`),
    // the only other store the constant 0 of the match's no-arm path, which a tuple result never
    // is (GRC_NO_CLOSUREPARAMETEREXITTUPLE keeps such a store an exit's).
    private bool IsDeadJoinRead(int temp, int depth)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSUREPARAMETEREXITTUPLE") is not null
            || depth > 4
            || DefinitionOf(temp) is not IrInst.LoadLocal load)
        {
            return false;
        }

        bool stored = false;
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is not IrInst.StoreLocal store || store.Slot != load.Slot)
            {
                continue;
            }

            stored = true;
            if (!IsUnreachableInstruction(index)
                && DefinitionOf(store.Source) is not IrInst.LoadConstInt { Value: 0 }
                && !IsDeadJoinRead(store.Source, depth + 1))
            {
                return false;
            }
        }

        return stored;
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
