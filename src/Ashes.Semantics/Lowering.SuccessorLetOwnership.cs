using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool SuccessorLetOwnershipEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETOWNS") is null;

    // A `let` whose name is an argument of the enclosing loop's tail self call is consumed by the
    // back edge, which copies the bound cell and releases the references its children hold. Its
    // value therefore keeps the body's ownership demand: a constructor in it takes a reference of
    // its own to a child bound out of the loop's parameter (`Full(s) -> Full(s)`), where a
    // borrowing cell had its child released by the copy and again with the parameter
    // (GRC_NO_SUCCESSORLETOWNS).
    private LoweredValueRequest SequentialLetValueRequest(Expr.Let let, LoweredValueRequest request)
    {
        LoweredValueRequest valueRequest = LetValueRequest(request);
        EnterSuccessorLetCells(let);
        if (!SuccessorLetOwnershipEnabled
            || !request.ConsumerCanOwn
            || _tcoCtx is not { } loop
            || !PassesNameToTailSelfCall(let.Body, let.Name, loop.SelfName, loop.ParamCount))
        {
            return valueRequest;
        }

        _successorOwnedLets.Add(let);
        return valueRequest with { ConsumerCanOwn = true };
    }

    private static bool SuccessorLetExitKeepEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETEXITKEEP") is null;

    private readonly HashSet<Expr.Let> _successorOwnedLets = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<List<IrInst>, HashSet<int>> _successorOwnedLetSlotsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void NoteSuccessorOwnedLetSlot(Expr.Let let, int slot, TypeRef type)
    {
        if (!_successorOwnedLets.Contains(let))
        {
            NoteReadLetTuple(let, slot, type);
            return;
        }

        if (!_successorOwnedLetSlotsByBody.TryGetValue(_inst, out HashSet<int>? slots))
        {
            slots = [];
            _successorOwnedLetSlotsByBody[_inst] = slots;
        }

        slots.Add(slot);
        NoteSuccessorLetCell(let, slot, type);
    }

    // A pair a loop builds over names matched out of its parameter only to read it (`| (_, h :: t) ->
    // let w = (h, t) in size(w)`) holds the same references as one it hands on, and no owner:
    // released as a successor's cell is, wherever the `let` ends without handing it on
    // (GRC_NO_READLETTUPLE).
    private void NoteReadLetTuple(Expr.Let let, int slot, TypeRef type)
    {
        if ((let.Value is Expr.TupleLit || (IsReadLetOfChosenCell(let.Value) && !IsAnswerOfLet(let))) && Environment.GetEnvironmentVariable("GRC_NO_READLETTUPLE") is null)
        {
            NoteSuccessorLetCell(let, slot, type);
        }
        else if (Prune(type) is TypeRef.TList list && Environment.GetEnvironmentVariable("GRC_NO_READLETLISTCELL") is null)
        {
            NoteReadLetListCells(let, slot, new TypeRef.TTuple([list.Element, list]));
        }
    }

    // The same for a cell a match or an if answers (`let q = match st with | (s, js) -> ("p", js) in let
    // recursive inner j a = .. q ..`): whether each cell reaching the `let` holds references of its
    // own is asked where it is released (GRC_NO_READLETCHOSENCELL).
    private static bool IsReadLetOfChosenCell(Expr value)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_READLETCHOSENCELL") is not null)
        {
            return false;
        }

        Expr answer = value;
        while (answer is Expr.Let let)
        {
            answer = let.Body;
        }

        return answer is Expr.Match or Expr.If || (answer is Expr.TupleLit && !ReferenceEquals(answer, value));
    }

    // Whether the `let` answers the cell it binds, under its name or another (`(let p = match st with
    // | (s, js) -> (s, js) in p, given (j) -> show(st))` as a loop's successor): the cell is handed on
    // with the `let`'s value, no end of the `let` releases it, and the copy of what it is part of may
    // borrow its children (GRC_NO_READLETANSWERSCELL).
    private static bool IsAnswerOfLet(Expr.Let let)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_READLETANSWERSCELL") is not null)
        {
            return false;
        }

        string name = let.Name;
        Expr answer = let.Body;
        while (answer is Expr.Let inner)
        {
            if (inner.Value is Expr.Var renamed && string.Equals(renamed.Name, name, StringComparison.Ordinal))
            {
                name = inner.Name;
            }
            else if (string.Equals(inner.Name, name, StringComparison.Ordinal))
            {
                return false;
            }

            answer = inner.Body;
        }

        return answer is Expr.Var answered && string.Equals(answered.Name, name, StringComparison.Ordinal);
    }

    // A list cell a loop puts in front of a list matched out of its parameter (`| e :: rest -> let y =
    // 1 :: e in rev(rest)(y :: acc)`) holds a reference to that list as such a pair does: the counted
    // cell it is consed into holds a copy, and the reference stayed behind. The cell has the layout of
    // a pair of its head and its tail, and is released as one. Of several such cells (`a :: b :: e`)
    // each is, the inner ones from slots of their own; a tail written as a list literal is left out
    // (GRC_NO_READLETLISTCELL).
    private void NoteReadLetListCells(Expr.Let let, int slot, TypeRef.TTuple cellType)
    {
        int? cell = (FindLastInstruction(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot) is int bound and >= 0)
            ? ((IrInst.StoreLocal)_inst[bound]).Source
            : null;
        for (Expr value = let.Value; value is Expr.Cons cons && cons.Tail is not Expr.ListLit; value = cons.Tail)
        {
            NoteSuccessorLetCell(let, slot, cellType);
            if (cons.Tail is not Expr.Cons
                || cell is not int outer
                || ConstructionWordSource(outer, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)) is not int inner)
            {
                return;
            }

            cell = inner;
            slot = NewLocal();
            Emit(new IrInst.StoreLocal(slot, inner));
        }
    }

    // The slots a loop result's copy does not follow when it withdraws the retains its cells were
    // built with: a cell bound by a successor `let` also reaches the back edge, whose copy releases
    // the references the cell's children hold, so its retains stay (GRC_NO_SUCCESSORLETEXITKEEP).
    private HashSet<int> ResultCopyCarrierSlots(HashSet<int> parameterSlots)
    {
        if (!SuccessorLetExitKeepEnabled
            || !_successorOwnedLetSlotsByBody.TryGetValue(_inst, out HashSet<int>? slots))
        {
            return parameterSlots;
        }

        return [.. parameterSlots, .. slots];
    }

    // A let that only renames the value (`let b = a in loop(i + 1)(n)(b)(b :: acc)`): the self call
    // passes the same value under the new name. The readers that follow a name to the self call
    // stopped at the rename, so the cell bound to `a` was not asked to own the parts it stores
    // while the back edge still released them with the copy (GRC_NO_SUCCESSORLETALIAS).
    private static bool IsSuccessorLetAlias(Expr.Let let, string name)
        => let.Value is Expr.Var aliased
            && string.Equals(aliased.Name, name, StringComparison.Ordinal)
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETALIAS") is null;

    private static bool PassesNameToTailSelfCall(Expr body, string name, string selfName, int paramCount)
    {
        switch (body)
        {
            case Expr.If iff:
                return PassesNameToTailSelfCall(iff.Then, name, selfName, paramCount)
                    || PassesNameToTailSelfCall(iff.Else, name, selfName, paramCount);
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    HashSet<string> binders = new(StringComparer.Ordinal);
                    CollectPatternBinders(matchCase.Pattern, binders);
                    if (!binders.Contains(selfName)
                        && !binders.Contains(name)
                        && PassesNameToTailSelfCall(matchCase.Body, name, selfName, paramCount))
                    {
                        return true;
                    }
                }

                return false;
            case Expr.Let inner:
                return !string.Equals(inner.Name, selfName, StringComparison.Ordinal)
                    && !string.Equals(inner.Name, name, StringComparison.Ordinal)
                    && (PassesNameToTailSelfCall(inner.Body, name, selfName, paramCount)
                        || (IsSuccessorLetAlias(inner, name) && PassesNameToTailSelfCall(inner.Body, inner.Name, selfName, paramCount)));
            case Expr.Call call:
                List<Expr> arguments = [];
                return CollectCallArgs(call, arguments) is Expr.Var root
                    && string.Equals(root.Name, selfName, StringComparison.Ordinal)
                    && arguments.Count == paramCount
                    && arguments.Exists(argument => argument is Expr.Var passed && string.Equals(passed.Name, name, StringComparison.Ordinal));
            default:
                return false;
        }
    }
}
