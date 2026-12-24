using Ashes.Frontend;

namespace Ashes.Semantics;

// A call applying the closure a generic function read out of an unknown call's result
// (`closPart(pairs(xs))(i)(9)`, `closPart f i = match f(i)(2) with | (_, _, g) -> g`). `closPart` can
// neither release the tuple `f` made, which `g` was read from, nor name what it returns, and hands
// both the stage and the tuple to a caller offering a list of owners
// (Lowering.UnknownStageOwner.cs). Only a call's last application offered one, and the closure's own
// result is what that one answers for. The application returning the closure now offers a list as
// well, held until the whole call is finished: a scalar, or a text the call owns a counted reference
// or copy of, holds nothing of the owners, and they are released behind it as the last application's
// are. Any other result asks for nothing here, nor does a stage whose type the callee knows: such a
// closure is settled by the callee's own hand-over (GRC_NO_OWNERSOFOPENSTAGERESULT).
public sealed partial class Lowering
{
    private static bool OwnersOfOpenStageResultEnabled
        => UnknownStageArgumentOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_OWNERSOFOPENSTAGERESULT") is null;

    // The call whose stage asks for owners, by its argument list, until the stage is applied.
    private List<Expr>? _stageOwnersAskedBy;

    // The cells such stages were given, until their call is finished.
    private readonly Dictionary<List<Expr>, List<int>> _stageOwnerCells = new(ReferenceEqualityComparer.Instance);

    private bool AsksOwnersOfOpenStageResult(Expr rootExpr, List<Expr> arguments, int index, TypeRef stageType)
    {
        if (!OwnersOfOpenStageResultEnabled
            || !UnknownStageOwnerEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || _unknownStageFunctionLabels.Count == 0
            || _appliedKeptOwnerContract is not null
            || CallRoot(rootExpr) is not Expr.Var
            || SchemeResultType(rootExpr, index + 1) is not { Type: TypeRef.TVar, Quantified: true }
            || !CalleeMayApplyUnknownStages(rootExpr, index + 1)
            || HandsNoStageOver(rootExpr, arguments[..(index + 1)]))
        {
            return false;
        }

        TypeRef result = Prune(stageType);
        for (int remaining = arguments.Count - index - 1; remaining > 0; remaining--)
        {
            if (result is not TypeRef.TFun stage)
            {
                return false;
            }

            result = Prune(stage.Ret);
        }

        return CanArenaReset(result) || result is TypeRef.TStr;
    }

    // Only a stage called with no request for its own result: one handed over whole, or copied into
    // the arena, is answered for by those.
    private void SettleStageOwnersRequest(bool requestsArenaResult, int[]? tupleResultParts)
    {
        if (_stageOwnersAskedBy is not null && (requestsArenaResult || tupleResultParts is not null))
        {
            _stageOwnersAskedBy = null;
            _asksUnknownStageOwners = null;
        }
    }

    // Behind the stage's application: its cell waits for the end of the call.
    private void KeepStageOwnersForTheCall()
    {
        if (_stageOwnersAskedBy is not { } arguments)
        {
            return;
        }

        _stageOwnersAskedBy = null;
        if (_unknownStageOwnersRequest is not var (cellTemp, _, _))
        {
            return;
        }

        _unknownStageOwnersRequest = null;
        if (!_stageOwnerCells.TryGetValue(arguments, out List<int>? cells))
        {
            cells = [];
            _stageOwnerCells[arguments] = cells;
        }

        cells.Add(cellTemp);
    }

    // With the call finished and its result settled, nothing reads the stages again.
    private void ReleaseStageOwnersOfCall(List<Expr> arguments, (int Temp, TypeRef Type) result)
    {
        if (!_stageOwnerCells.Remove(arguments, out List<int>? cells)
            || (!CanArenaReset(Prune(result.Type)) && !IsRuntimeManagedResultTemp(result.Temp)))
        {
            return;
        }

        foreach (int cellTemp in cells)
        {
            MoveRestoredHandOverMaskCellToStack(cellTemp);
            ReleaseUnknownStageOwners(cellTemp);
        }
    }
}
