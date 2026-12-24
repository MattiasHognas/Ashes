using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A cell of a type with a function field over a fresh counted value that replaces a loop parameter
/// (<c>let w = Jobs(churn(3)([])) in loop(i + 1)(w)</c>). The arena cell releases nothing and the
/// value's owned slot was overwritten by the next iteration's, so only the last one was released.
/// Before the slot is stored it now hands what it holds, the value the earlier iteration's cell
/// gave the parameter, to a slot of its own, which a back edge releases once no successor can hold
/// it: none names a parameter the cell may have been handed to, or a name bound from one
/// (<c>GRC_NO_REPLACEDCELLFRESHFIELD</c>). The value is not copied, so a loop that keeps one cell
/// keeps one list.
/// </summary>
public sealed partial class Lowering
{
    private static bool ReplacedCellFreshFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_REPLACEDCELLFRESHFIELD") is null;

    // Where a cell enters the loop's parameters: through the let bound to it, or built in the self
    // call's argument at a position. For a tuple's part, the tuple and the places leading to the part,
    // from the outermost tuple inwards.
    private sealed record ReplacedCellEntry(TcoContext Loop, string? LetName, int Position, Expr.TupleLit? Tuple = null, IReadOnlyList<int>? Path = null);

    // Kept by loop and slot: a back edge's releases are emitted into an instruction list of their
    // own, and slots are numbered per function.
    private readonly Dictionary<(TcoContext Loop, int Slot), ReplacedCellEntry> _replacedCellPredecessors = [];

    // The let whose value is being lowered, when that value is a constructor applied, or a tuple or
    // a list cell written, in tail position of a loop.
    private Expr.Let? _loopCellLet;

    private Expr.Let? EnterLoopCellLet(Expr.Let let)
    {
        Expr.Let? outer = _loopCellLet;
        _loopCellLet = ReplacedCellFreshFieldEnabled && _tcoCtx is { InTailPosition: true } && (let.Value is Expr.TupleLit or Expr.Cons || IsConstructorExpression(let.Value)) ? let : null;
        return outer;
    }

    // The loop of an async `let recursive` helper releases no such slot at its back edge: the reference
    // its cell took to a counted let (`let t = tx(i) in let r = Hold(t)(f) in go(i - 1)(r)`) is kept
    // on the list beside the loop, where a fresh field of the cell is kept
    // (Lowering.FreshFieldLeftToSuccessor.cs), and has no slot for an earlier value
    // (GRC_NO_TASKLOOPREPLACEDCELLFIELD).
    private bool KeepsReplacedCellFieldsOfTaskLoop
        => !TaskBodyKeepsNoOwnerList
            && Environment.GetEnvironmentVariable("GRC_NO_TASKLOOPREPLACEDCELLFIELD") is null;

    // The constants the pushes onto such lists wait behind, each with its list's slot.
    private readonly List<(IrInst Constant, int ListSlot)> _taskLoopFieldLists = [];

    // Pushes the reference the slot still holds from an earlier turn. The type of the loop's result is
    // not known yet, so the push waits behind a constant the return may switch off.
    private void KeepReplacedCellFieldOfTaskLoop(int ownedSlot, TypeRef fieldType, int valueTemp, TypeRef? cellType)
    {
        int guardTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(guardTemp, 1));
        IrInst constant = _inst[^1];
        string skipLabel = NewLabel("task_loop_field_list_off");
        Emit(new IrInst.JumpIfFalse(guardTemp, skipLabel));
        int registered = _generalRcOwnedSlots.Count;
        KeepFreshFieldLeftToSuccessor(ownedSlot, -1, fieldType, valueTemp, cellType);
        Emit(new IrInst.Label(skipLabel));
        if (_generalRcOwnedSlots.Count > registered)
        {
            _taskLoopFieldLists.Add((constant, _generalRcOwnedSlots[registered].Slot));
        }
    }

    // At the loop's return: a list its result may reach (`if i == 0 then st else ..`) is released by
    // nobody, so nothing is pushed onto it.
    private void SwitchOffKeptTaskLoopFieldLists(List<GeneralRcOwnedSlot> releasable)
    {
        if (!_inCoroutineBody)
        {
            return;
        }

        foreach ((IrInst constant, int listSlot) in _taskLoopFieldLists)
        {
            int index = releasable.Exists(owned => owned.Slot == listSlot) ? -1 : _inst.FindIndex(instruction => ReferenceEquals(instruction, constant));
            if (index >= 0)
            {
                _inst[index] = ((IrInst.LoadConstInt)constant) with { Value = 0 };
            }
        }
    }

    private ReplacedCellEntry? ReplacedCellEntryOf(TypeRef cellType, IReadOnlyList<Expr> arguments)
    {
        if (!ReplacedCellFreshFieldEnabled
            || !GeneralRcEnabled
            || (_inCoroutineBody && !KeepsReplacedCellFieldsOfTaskLoop)
            || _tcoCtx is not { TmcShapePresent: false, Body: not null } tco
            || !(_inCoroutineBody ? IsClosureHolderType(cellType, throughFields: true) : RequestsClosureHolderResult(cellType)))
        {
            return null;
        }

        if (_loopCellLet is { } let && IsConstructionOf(let.Value, arguments))
        {
            return new ReplacedCellEntry(tco, let.Name, -1);
        }

        return _loweringTcoBackEdgeArguments
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, tco)
            && tco.ParamSlots.IndexOf(destination.Slot) is >= 0 and int position
            ? new ReplacedCellEntry(tco, null, position)
            : null;
    }

    // Before the owned slot of the cell's field is stored; -1 for any other cell. Given the field's
    // type, an earlier value the back edge left to a successor is kept.
    private int SaveReplacedCellField(ReplacedCellEntry? entry, int ownedSlot, TypeRef? keptType = null)
        => entry is null || _inCoroutineBody ? -1 : SaveGeneralRcOwnedPredecessor(ownedSlot, replacedFieldType: keptType);

    // The origin ties the predecessor to its owned slot at the return: a result that reaches this
    // iteration's value reaches the earlier one the same way. At a back edge the rules for call
    // results do not judge it: the owned slot is never read (the cell holds the value itself), which
    // they would take for a value out of reach.
    private void NoteReplacedCellPredecessor(ReplacedCellEntry? entry, int predecessorSlot, int ownedSlot, TypeRef type)
    {
        if (entry is not null && predecessorSlot >= 0)
        {
            RegisterGeneralRcOwnedPredecessor(predecessorSlot, type, binders: null, origin: ownedSlot);
            _replacedCellPredecessors[(entry.Loop, predecessorSlot)] = entry;
            _ = _replacedCellFieldSlots.Add((_inst, ownedSlot));
            _ = _replacedCellFieldSlots.Add((_inst, predecessorSlot));
        }
    }

    private static bool AliasOwnerPredecessorReachEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ALIASOWNERPREDECESSORREACH") is null;

    // The reference kept beside an arena value a let bound (`let w = Jobs(names) in loop(w :: acc)`)
    // is one to a value the cells of `w` point at, and no read of the slot shows it: judged as a
    // call's result it was released at the next back edge while the accumulator held `w`. It is
    // judged by where the let's name goes instead, as the field of a replaced cell is.
    private void NoteAliasOwnerPredecessor(int predecessorSlot, string aliasName)
    {
        if (AliasOwnerPredecessorReachEnabled
            && predecessorSlot >= 0
            && (_tcoCtx ?? _generalRcBackEdgeLoop) is { } loop)
        {
            _replacedCellPredecessors[(loop, predecessorSlot)] = new ReplacedCellEntry(loop, aliasName, -1);
        }
    }

    // Whether the predecessor is such a cell's: released here when out of reach, else left alone.
    private bool SettledReplacedCellPredecessor(PendingTcoReset info, GeneralRcOwnedSlot predecessor)
    {
        if (!_replacedCellPredecessors.TryGetValue((info.Tco, predecessor.Slot), out ReplacedCellEntry? entry))
        {
            return false;
        }

        if (IsReplacedCellOutOfReach(info, entry))
        {
            EmitGeneralRcOwnedSlotDrops([predecessor]);
        }

        return true;
    }

    private bool IsReplacedCellOutOfReach(PendingTcoReset info, ReplacedCellEntry entry)
    {
        if (info.Tco.Body is not { } body
            || info.Tco.SelfCallParameterFlow is not { } flow)
        {
            return false;
        }

        if (IsReplacedElementOutOfReach(info, entry))
        {
            return true;
        }

        List<string> parameters = info.Tco.ParamNames;
        HashSet<int> holders = entry.LetName is { } name
            ? CollectSelfCallPositionsMentioning(info.Tco.SelfName, parameters, body, CollectDerivedNames(body, [name], parameters, info.Tco.FlowPolicy), info.Tco.FlowPolicy)
            : [entry.Position];
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach ((int position, HashSet<int> sources) in flow)
            {
                changed |= sources.Overlaps(holders) && holders.Add(position);
            }
        }

        HashSet<string> holding = CollectDerivedNames(
            body,
            holders.Where(position => position < parameters.Count).Select(position => parameters[position]),
            parameters,
            info.Tco.FlowPolicy);
        return Enumerable.Range(0, info.ArgExpressions.Length).All(index =>
            CanArenaReset(Prune(info.ArgTypes[index]))
            || !FreeVars(info.ArgExpressions[index], new HashSet<string>(StringComparer.Ordinal)).Overlaps(holding));
    }
}
