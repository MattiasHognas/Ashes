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
        if (let.Value is Expr.TupleLit && Environment.GetEnvironmentVariable("GRC_NO_READLETTUPLE") is null)
        {
            NoteSuccessorLetCell(let, slot, type);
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
                    && PassesNameToTailSelfCall(inner.Body, name, selfName, paramCount);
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
