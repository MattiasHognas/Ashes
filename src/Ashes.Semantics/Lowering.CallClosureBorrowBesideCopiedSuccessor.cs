using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure a call built over a `let` owner of the iteration (`let made = mk(xs) in let next =
    // both(g)(made)`) borrows the owner through an environment this function never wrote, and a
    // counted copy of that closure copies the environment's words as they are: the copy borrows the
    // owner as the original did. A back edge whose successor is copied onto the counted heap
    // (`loop(i - 1)(given (k) -> next(k) + ".")`, the wrapper's normalizer copying `next`) therefore
    // still reads the owner in the next round, and released it all the same. Such a back edge keeps
    // every owner a call's closure borrowed, whatever the placement of the position the closure is
    // handed to: a leak instead of a use after free (GRC_NO_CALLCLOSUREBORROWKEPT).
    private static bool CallClosureBorrowKeptEnabled
        => LoopHandedStageClosureOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_CALLCLOSUREBORROWKEPT") is null;

    // The owners of the iteration a call's closure borrowed, at a self call handing a closure value
    // of the iteration on: true for one parked here, false for one the back edge keeps.
    private Dictionary<OwnershipInfo, bool> OwnersBorrowedByCallClosureHandedOn(TcoContext tco, List<Expr> arguments, TypeRef[] types, IReadOnlyList<OwnershipInfo> iterationOwnedDrops)
    {
        Dictionary<OwnershipInfo, bool> borrowed = new(ReferenceEqualityComparer.Instance);
        if (!CallClosureBorrowKeptEnabled || !HandsOnIterationClosureValue(tco, arguments, types, insideAnotherValue: false))
        {
            return borrowed;
        }

        bool insideAnotherValue = HandsOnIterationClosureValue(tco, arguments, types, insideAnotherValue: true);
        List<int> borrowingParameters = ParametersHandedABorrowingClosure(tco, arguments, types);
        foreach (OwnershipInfo owned in iterationOwnedDrops)
        {
            if (owned.BorrowedByArenaClosure
                && _arenaClosureBorrowers.TryGetValue(owned, out List<Expr.Lambda>? borrowers)
                && borrowers is null)
            {
                borrowed[owned] = TryParkOwnerBorrowedByCallClosure(owned, insideAnotherValue || LiteralArgumentBorrows(arguments, types, owned), borrowingParameters);
            }
        }

        return borrowed;
    }

    // `go(i - 1)(wrap(given (u) -> joinAll("")(xs)))`, `joinAll` a local function with a trait
    // requirement: the closure `wrap` answers holds the literal, whose captures have no counted copy,
    // so the closure stays an arena value to the loop's end and is returned as it is, borrowing `xs`
    // as one inside another value does (GRC_NO_LITERALARGUMENTBORROWREACHEDBYSLOT).
    private bool LiteralArgumentBorrows(List<Expr> arguments, TypeRef[] types, OwnershipInfo owned)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LITERALARGUMENTBORROWREACHEDBYSLOT") is not null
            || NameOfLocalSlot(owned.Slot) is not { } name)
        {
            return false;
        }

        for (int i = 0; i < arguments.Count && i < types.Length; i++)
        {
            if (Prune(types[i]) is TypeRef.TFun function
                && !IsClosureTypeAdmitted(function)
                && AllNodesOf(arguments[i]).OfType<Expr.Lambda>().Any(literal => MentionsVar(literal, name)))
            {
                return true;
            }
        }

        return false;
    }

    // Under the general contract the owner is not left to nobody: at the self call a second
    // reference goes onto a list the function releases when the loop returns, and the back edge
    // releases the iteration's own reference as it does any other. One list cell for each round
    // (GRC_NO_CALLCLOSUREBORROWPARKED).
    //
    // A closure handed on inside another value (`latest(n - 1)(Some(two(t)(g(Unit))))`, in a tuple,
    // a record or a constructor) is returned inside it as it is, an arena value still borrowing the
    // owner, and the list was released behind it all the same: its caller read a freed text. The
    // list is tied to the owner's slot there, so a result reaching the slot keeps the list, and the
    // caller that asks for the owners behind the result is handed it
    // (GRC_NO_PARKEDBORROWREACHEDBYSLOT).
    //
    // A closure handed on as the parameter itself, of a function type whose closures borrow what
    // they capture wherever they are copied, is returned borrowing the owner as well. The result is
    // read from the parameter then, not from the owner's slot, so there the list is tied to the
    // parameter's, one list for each parameter handed such a closure
    // (GRC_NO_PARKEDBORROWREACHEDBYPARAMETER).
    private bool TryParkOwnerBorrowedByCallClosure(OwnershipInfo owned, bool insideAnotherValue, List<int> borrowingParameters)
    {
        if (!GeneralRcEnabled
            || owned is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, Type: { } type }
            || owned.FrameDepth != _lambdaDepth
            || Environment.GetEnvironmentVariable("GRC_NO_CALLCLOSUREBORROWPARKED") is not null)
        {
            return false;
        }

        string doneLabel = NewLabel("call_closure_borrow_not_counted");
        int ownerTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownerTemp, owned.Slot));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, ownerTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.RcDup(NewTemp(), ownerTemp, RuntimeManaged: true));
        KeepOwnerBehindArenaValue(ownerTemp, Prune(type), ownerTemp);
        if (insideAnotherValue && Environment.GetEnvironmentVariable("GRC_NO_PARKEDBORROWREACHEDBYSLOT") is null)
        {
            _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { KeptOf = owned.Slot, HandedOwnersOf = -1 };
            _parkedOwnersTiedToTheirSlot.Add(owned);
            _ = _parkedBorrowLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
        }
        else if (!insideAnotherValue)
        {
            TieParkedOwnerToParameters(ownerTemp, Prune(type), borrowingParameters);
        }

        Emit(new IrInst.Label(doneLabel));
        return true;
    }

    private readonly HashSet<(List<IrInst> Body, int Slot)> _parkedBorrowLists = [];

    // A loop returning the closure itself (`last(i - 1)(wrapped(given (u) -> joined("")(xs)))`, `joined`
    // a local function with a trait requirement) kept the list its closure reads, and handed the
    // caller that asked its other owners only: the last rounds' lists were left behind on every call.
    // The list holds the references the self calls parked and nothing else, so it goes with them
    // (GRC_NO_PARKEDBORROWBEHINDCLOSURERESULT).
    private bool IsParkedBorrowList(GeneralRcOwnedSlot owned)
        => Environment.GetEnvironmentVariable("GRC_NO_PARKEDBORROWBEHINDCLOSURERESULT") is null
            && _parkedBorrowLists.Contains((_inst, owned.Slot));

    private void TieParkedOwnerToParameters(int ownerTemp, TypeRef type, List<int> parameterSlots)
    {
        for (int index = 0; index < parameterSlots.Count; index++)
        {
            if (index > 0)
            {
                Emit(new IrInst.RcDup(NewTemp(), ownerTemp, RuntimeManaged: true));
                KeepOwnerBehindArenaValue(ownerTemp, type, ownerTemp);
            }

            _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { KeptOf = parameterSlots[index] };
        }
    }

    // The slots of the closure parameters this self call hands a closure value of the iteration
    // whose copies own nothing of what it captured: the type is not admitted to counted data.
    private List<int> ParametersHandedABorrowingClosure(TcoContext tco, List<Expr> arguments, TypeRef[] types)
        => Environment.GetEnvironmentVariable("GRC_NO_PARKEDBORROWREACHEDBYPARAMETER") is not null
            ? []
            : [.. Enumerable.Range(0, Math.Min(Math.Min(arguments.Count, types.Length), tco.ParamSlots.Count))
                .Where(index => Prune(types[index]) is TypeRef.TFun function
                    && !IsClosureDataAdmissible(function)
                    && NamesIterationArenaClosureValue(tco, arguments[index]))
                .Select(index => tco.ParamSlots[index])];

    private bool HandsOnIterationClosureValue(TcoContext tco, List<Expr> arguments, TypeRef[] types, bool insideAnotherValue)
    {
        for (int i = 0; i < arguments.Count && i < types.Length; i++)
        {
            if (!(insideAnotherValue && Prune(types[i]) is TypeRef.TFun)
                && !HoldsNoArenaClosure(types[i], new HashSet<string>(StringComparer.Ordinal))
                && NamesIterationArenaClosureValue(tco, arguments[i]))
            {
                return true;
            }
        }

        return false;
    }
}

public sealed partial class Lowering
{
    // An owner parked at the self call has a second reference on the loop's list, which outlives
    // every round that can read it. The back edge releases the round's own reference whatever a
    // successor left in the arena may reach (`loop(i + 1)(n)(part(x))`, the call's list of closures
    // over a part of the matched value): held back for such a successor as an owner without a
    // parked reference is, it was released by no one, and the list's reference alone went at the
    // function's return (GRC_NO_PARKEDOWNERRELEASEDATBACKEDGE).
    //
    // Only where the list is tied to the owner's slot, so that a result reaching the slot keeps
    // it. A closure handed on as the parameter itself (`bound(i + 1)(n)(if c then adder(xs)(i)
    // else h)`) may be returned as it is to a caller asking for the owners behind it
    // (`bound(0)(n)(adder([])(3))(1)`), and the untied list is released behind that result: with
    // the round's reference gone too, the caller's application read a freed list. There the
    // round's reference stays held back, two cells a round until the program ends.
    private bool IsParkedBehindHandedOnCallClosure(PendingTcoReset info, OwnershipInfo owned)
        => Environment.GetEnvironmentVariable("GRC_NO_PARKEDOWNERRELEASEDATBACKEDGE") is null
            && info.BorrowedByCallClosureHandedOn.TryGetValue(owned, out bool parked)
            && parked
            && _parkedOwnersTiedToTheirSlot.Contains(owned);

    private readonly HashSet<OwnershipInfo> _parkedOwnersTiedToTheirSlot = new(ReferenceEqualityComparer.Instance);
}
