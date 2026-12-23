using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The owners of the fields of an arena cell that replaces a loop parameter (<c>let names =
/// churn(3)([]) in let w = Jobs(names) in loop(i + 1)(w)</c>), when the cell's type has a function
/// field the closure data gate declines. The back edge copies no such cell, so nothing balanced the
/// reference the cell took to a counted let, and the values its last cells hold had no owner at the
/// return. The reference gets the owned slot a fresh field has (Lowering.ReplacedCellFreshField.cs),
/// a value the back edge leaves to a successor moves onto a list beside the loop, and a function
/// returning such a cell hands what it kept to a caller that asks.
/// </summary>
public sealed partial class Lowering
{
    private static bool ReplacedCellRetainedFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_REPLACEDCELLRETAINEDFIELD") is null;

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
                    && IsConstructionOf(successors[entry.Position], arguments)))
            || argument is not Expr.Var variable
            || !TakesReferenceForCell(temp)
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
        if (Environment.GetEnvironmentVariable("GRC_NO_REPLACEDCELLFIELDKEPT") is not null)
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
    private bool KeepsAliasOwnerOfEveryRound(string aliasName, TypeRef ownerType)
        => Environment.GetEnvironmentVariable("GRC_NO_ALIASOWNERKEPT") is null
            && ReplacedCellRetainedFieldEnabled
            && _tcoCtx is { TmcShapePresent: false }
            && !_inCoroutineBody
            && LookupOwnedValue(aliasName)?.Type is { } aliasType
            && RequestsClosureHolderResult(aliasType)
            && !IsGeneralRcValueType(ownerType)
            && !RequestsClosureHolderResult(ownerType)
            && !ReachesNonRegularType(ownerType);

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
            && RequestsClosureHolderResult(cellType))
        {
            _ = _replacedCellFieldSlots.Add((_inst, owned.Slot));
        }
    }

    // A function that is no loop and returns such cells in a list, a tuple or a constructor (`wrap n =
    // [Cell([text(n)])]`): the values the cells read wait in owned slots of the function, and one of a
    // type of no contract value, a list of texts or a text, was left to nobody where the result
    // reaches it. It is handed over with the result (GRC_NO_SLOTSBEHINDARENAHOLDERS). A cell that is
    // the whole result is handed over counted, its slot's reference in it.
    private void NoteOwnedSlotsBehindArenaHolders(TypeRef resultType, bool settledOtherwise)
    {
        if (settledOtherwise
            || Environment.GetEnvironmentVariable("GRC_NO_SLOTSBEHINDARENAHOLDERS") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || HasFreeTypeVariables(resultType)
            || RequestsClosureHolderResult(resultType)
            || !(BorrowsOwnersAsHolderList(resultType) || IsMixedHolderResult(resultType) || IsRecordHoldingClosure(resultType)))
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots.Where(owned => IsPlainSlotBehindArenaResult(owned) && IsWrappedOwnFieldType(owned.Type)))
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
        => Environment.GetEnvironmentVariable("GRC_NO_REPLACEDCELLOWNERHANDED") is null
            && (IsReplacedCellFieldSlot(owned) || (owned.KeptOf >= 0 && _replacedCellFieldSlots.Contains((_inst, owned.KeptOf))));
}
