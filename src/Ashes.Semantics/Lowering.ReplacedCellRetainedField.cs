using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The owners of the fields of an arena cell that replaces a loop parameter (<c>let names =
/// churn(3)([]) in let w = Jobs(names) in loop(i + 1)(w)</c>), when the cell's type has a function
/// field the closure data gate declines. The back edge copies no such cell, so nothing balanced the
/// reference the cell took to a counted let, and the values its last cells hold had no owner at the
/// return. The reference gets the owned slot a fresh field has (Lowering.ReplacedCellFreshField.cs),
/// a value the back edge leaves to a successor moves onto a list beside the loop, and a function
/// returning such a cell hands what it kept to a caller that asks
/// (<c>GRC_NO_REPLACEDCELLRETAINEDFIELD</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ReplacedCellRetainedFieldEnabled =>
        RuleSwitches.REPLACEDCELLRETAINEDFIELD;

    // The slots owning a field of a replaced cell, and the slots of their earlier values.
    private readonly HashSet<(List<IrInst> Body, int Slot)> _replacedCellFieldSlots = [];

    // The counted lets a let-bound cell reads through a slot of its own.
    private readonly Dictionary<Expr.Let, List<OwnershipInfo>> _replacedCellOwners = new(ReferenceEqualityComparer.Instance);

    // A reference taken for the cell to a counted let of this frame. A cell written in the self call
    // is the parameter's whole successor: one consed there (`loop(Name(label) :: acc)`) is copied into
    // a counted accumulator, and that copy releases the reference.
    private bool IsRetainedFieldOfReplacedCell(ReplacedCellEntry? entry, IReadOnlyList<Expr> arguments, int index, int temp)
    {
        Expr argument = arguments[index];
        if (!ReplacedCellRetainedFieldEnabled
            || entry is null
            || (entry.LetName is null
                && !(_loweringSelfCallArguments is { } successors
                    && entry.Position < successors.Count
                    && IsConstructionAtEndOf(successors[entry.Position], arguments)))
            || argument is not Expr.Var variable
            || !TakesReferenceForCell(temp)
            || IsAccumulatedFieldOwner(temp)
            || LookupOwnedValue(variable.Name) is not { RuntimeManaged: true, IsDropped: false, PerceusPatternOwner: false } owner
            || owner.FrameDepth != _lambdaDepth
            || entry.Loop.ParamSlots.Contains(owner.Slot))
        {
            return false;
        }

        if (entry.LetName is not null && _loopCellLet is { } let)
        {
            if (!_replacedCellOwners.TryGetValue(let, out List<OwnershipInfo>? owners))
            {
                owners = [];
                _replacedCellOwners[let] = owners;
            }

            owners.Add(owner);
        }

        return true;
    }

    // The successor itself, or what a branch, a match arm or a let of it ends with
    // (`viewOnly(i + 1)(n)(more)(if i % 2 == 1 then Cell(more) else Cell([]))`): taken for a cell of
    // another place, the one behind a branch kept its reference with no owner
    // (GRC_NO_REPLACEDCELLBEHINDBRANCH).
    private static bool IsConstructionAtEndOf(Expr successor, IReadOnlyList<Expr> arguments)
        => IsConstructionOf(successor, arguments)
            || (RuleSwitches.REPLACEDCELLBEHINDBRANCH
                && successor switch
                {
                    Expr.If conditional => IsConstructionAtEndOf(conditional.Then, arguments) || IsConstructionAtEndOf(conditional.Else, arguments),
                    Expr.Match match => match.Cases.Any(matchCase => IsConstructionAtEndOf(matchCase.Body, arguments)),
                    Expr.Let let => IsConstructionAtEndOf(let.Body, arguments),
                    _ => false,
                });

    // The slot keeps the owner alive as long as the cell may be reached, so the let's name borrows it
    // no longer and no second reference is taken where the name is stored.
    private void ForgetOwnersOfReplacedLetCell(Expr.Let let)
    {
        if (_replacedCellOwners.Remove(let, out List<OwnershipInfo>? owners)
            && LookupOwnedValue(let.Name) is { BorrowedRuntimeOwners: { } borrowed })
        {
            borrowed.RemoveAll(owners.Contains);
        }
    }

    // Before the predecessor's slot is stored again: the back edge clears it when it releases the
    // value, so a value still there is one it left to a successor (`loop(i + 1)(last)(w)`, a cell
    // shifted into a second parameter). It moves onto a list released at the return, or handed over
    // with a result that reaches the slot (GRC_NO_REPLACEDCELLFIELDKEPT).
    private void KeepUnreleasedReplacedCellField(int predecessorSlot, int ownedSlot, TypeRef type)
    {
        if (!RuleSwitches.REPLACEDCELLFIELDKEPT)
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, predecessorSlot));
        KeepOwnerBehindArenaValue(heldTemp, Prune(type), heldTemp);
        _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { KeptOf = ownedSlot, HandedOwnersOf = -1 };
    }

    // A let-bound cell consed onto an accumulator beside the value it reads (`let w = Jobs(names) in
    // loop(names)(w :: acc)`) takes no copy of it: the reference kept beside the cell was left by the
    // back edge, which the accumulator still held, and overwritten by the next round's. It is kept
    // for the return as a replaced cell's field is. A value with a keep of its own type is left to
    // that one (GRC_NO_ALIASOWNERKEPT).
    private bool KeepsAliasOwnerOfEveryRound(string aliasName, TypeRef ownerType, TypeRef? callResultType)
        => RuleSwitches.ALIASOWNERKEPT
            && ReplacedCellRetainedFieldEnabled
            && _tcoCtx is { TmcShapePresent: false }
            && !_inCoroutineBody
            && LookupOwnedValue(aliasName)?.Type is { } aliasType
            && (RequestsClosureHolderResult(aliasType) || KeepsOwnerBehindPartOfHolder(aliasType) || CallAnswersDeclinedClosure(callResultType) || IsClosureListAlias(aliasType))
            && !IsGeneralRcValueType(ownerType)
            && !RequestsClosureHolderResult(ownerType)
            && !ReachesNonRegularType(ownerType);

    // The name is a list or tuple with closures in sight read out of the round's own value (`match
    // mks(i) with | x :: _ -> let a = x in let nx = (if c then a else st) in loop(i + 1)(n)(nx)(nx ::
    // acc)`): the successor stays in the arena beside the parameter it may be, so the back edge leaves
    // the reference taken of the round's value to it, and the next round stored over its predecessor
    // (GRC_NO_CLOSURELISTALIASOWNERKEPT).
    private bool IsClosureListAlias(TypeRef aliasType)
        => RuleSwitches.CLOSURELISTALIASOWNERKEPT
            && HoldsClosuresInSight(aliasType);

    // The name is an argument of a call answering a closure that stays in the arena (`let o = Some(t) in
    // go(n - 1)((Some(mkSome(o)), n) :: acc)`): the closure reads the cell for as long as the loop's
    // state holds it, whatever the cell's type (GRC_NO_CALLCLOSUREALIASOWNERKEPT).
    private bool CallAnswersDeclinedClosure(TypeRef? callResultType)
        => callResultType is not null
            && RuleSwitches.CALLCLOSUREALIASOWNERKEPT
            && DeclinedClosedFunctionType(callResultType) is not null;

    // Nothing is known of what a callee without a summary (a local function another one captured) does
    // with its argument. One answering a closure that stays in the arena may have built it over the
    // argument: with `o` naming a cell over a text, the text was released with its let while the
    // closure in the loop's list still read it (GRC_NO_UNKNOWNCALLEECLOSUREOVERALIAS).
    private bool UnknownCalleeAnswersDeclinedClosure(Expr rootExpr, TypeRef.TFun funType, int remainingArguments)
        => RuleSwitches.UNKNOWNCALLEECLOSUREOVERALIAS
            && GetOwnershipSummaryForCallRoot(rootExpr) is null
            && CallAnswersDeclinedClosure(CallResultType(funType, remainingArguments));

    // The name is the closure a pattern bound out of such a cell (`match ls(i) with | s :: js -> let a =
    // (let x = Ls(js, given (k) -> s) in match x with | Ls(_, g) -> Ls([], g) | o -> o) in loop(i +
    // 1)(n)(a)(a :: acc)`): the new cell holds the closure as the old one did, and the value the closure
    // reads lost its owner at the next round and at the return (GRC_NO_CLOSUREALIASOWNERKEPT).
    private bool KeepsOwnerBehindPartOfHolder(TypeRef aliasType)
        => RuleSwitches.CLOSUREALIASOWNERKEPT
            && Prune(aliasType) is TypeRef.TFun;

    // A cell a loop builds outside its self call's arguments (`if i == 7 then Jobs(names) else ..`): the
    // slot of a fresh value or a let's reference it holds is handed over with the result the same way
    // (Lowering.LoopExitCellField.cs has the parameters it reads).
    private void NoteLoopExitCellFieldSlot(TypeRef? cellType, GeneralRcOwnedSlot owned)
    {
        if (cellType is not null
            && LoopExitCellFieldEnabled
            && _tcoCtx is not null
            && _tcoArgumentDestination is null
            && !_loweringTcoBackEdgeArguments
            && (RequestsClosureHolderResult(cellType) || (ViewedOwnerOfHolderEnabled && IsRecordHoldingClosure(cellType))))
        {
            _ = _replacedCellFieldSlots.Add((_inst, owned.Slot));
        }
    }

    // Such a slot is handed over whatever its type: a list of texts is no contract value.
    private bool IsReplacedCellFieldSlot(GeneralRcOwnedSlot owned)
        => ReplacedCellRetainedFieldEnabled
            && KeptOwnerPlainSlotsEnabled
            && owned is { KeptOf: < 0, HandedOwnersOf: < 0 }
            && _replacedCellFieldSlots.Contains((_inst, owned.Slot));

    // The slot, or the list of what the back edges left of it: a function returning the cell itself
    // hands it over beside the result (GRC_NO_REPLACEDCELLOWNERHANDED).
    private bool IsReplacedCellOwner(GeneralRcOwnedSlot owned)
        => RuleSwitches.REPLACEDCELLOWNERHANDED
            && (IsReplacedCellFieldSlot(owned) || (owned.KeptOf >= 0 && _replacedCellFieldSlots.Contains((_inst, owned.KeptOf))));
}
