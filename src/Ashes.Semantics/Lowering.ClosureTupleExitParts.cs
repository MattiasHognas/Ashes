using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop whose exit builds an arena tuple of its closure parameters (`if n == 0 then (a, b)`): the
// parameters are counted closures the loop releases at its exit, so the tuple literal retains each
// one and the tuple's references are the only ones left. A caller copying the arena tuple into a
// counted one retains each closure again, and nobody released the arena tuple's references: every
// returned closure, its environment and what it captured stayed live.
//
// The closure elements are handed over through the tuple-parts request. A caller that copies the
// result asks for its closure elements; the loop's exit, when every arena cell its result can be
// stores each closure element as a retain of its own, writes the mask of those elements. The caller
// releases the elements the mask names once its copy holds its own references. A caller that does
// not ask, or a result on the reference-counted heap, leaves everything as it was
// (GRC_NO_CLOSURETUPLEEXITPARTS).
public sealed partial class Lowering
{
    private static bool ClosureTupleExitPartsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURETUPLEEXITPARTS") is null;

    // The loop functions whose exit hands the closure elements of an arena tuple result over, by
    // label: the element indices.
    private readonly Dictionary<string, int[]> _closureTupleExitPartLabels = new(StringComparer.Ordinal);

    private sealed record ClosureTupleExitGuard(List<IrInst> Body, int GuardTemp, int ResultTemp, List<int> Cells, int[] Parts);

    // The exit's mask writes, switched on when the function is finished and its cells still store
    // the retains (a later rule may withdraw one, or the function may return another value).
    private readonly List<ClosureTupleExitGuard> _closureTupleExitGuards = [];

    // The request of the call whose result is being restored, until its copy takes it.
    private (int ResultTemp, TupleResultPartsRequest Request)? _pendingClosureTupleExitParts;

    private int[]? ClosureTupleExitParts(string label, TypeRef resultType)
        => ClosureTupleExitPartsEnabled
            && IsCountedClosureTupleCallResult(resultType)
            && _closureTupleExitPartLabels.TryGetValue(label, out int[]? parts)
            && Prune(resultType) is TypeRef.TTuple tuple
            && Array.TrueForAll(parts, part => part < tuple.Elements.Count && Prune(tuple.Elements[part]) is TypeRef.TFun)
                ? parts
                : null;

    private int[] ClosureElementParts(TypeRef.TTuple tuple)
        => [.. Enumerable.Range(0, tuple.Elements.Count).Where(index => Prune(tuple.Elements[index]) is TypeRef.TFun)];

    // At the loop's exit, behind its parameter releases.
    private void EmitClosureTupleExitPartsMask(Expr.Lambda lam, TcoContext? tco, int bodyTemp, TypeRef bodyType)
    {
        if (!ClosureTupleExitPartsEnabled
            || tco is null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !IsCountedClosureTupleCallResult(bodyType)
            || !_appliedLambdaLabels.TryGetValue(lam, out string? label)
            || ArenaCellsOfResult(bodyTemp) is not { Count: > 0 } cells)
        {
            return;
        }

        int[] parts = ClosureElementParts((TypeRef.TTuple)Prune(bodyType));
        if (parts.Length == 0 || !CellsStoreOwnRetains(cells, parts))
        {
            return;
        }

        string skipLabel = NewLabel("closure_tuple_exit_parts_kept");
        int guardTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(guardTemp, 0));
        Emit(new IrInst.JumpIfFalse(guardTemp, skipLabel));
        EmitJumpUnlessTuplePartsRequested(bodyTemp, skipLabel);
        EmitOrIntoResultHandOverMask(parts);
        Emit(new IrInst.Label(skipLabel));
        _closureTupleExitGuards.Add(new ClosureTupleExitGuard(_inst, guardTemp, bodyTemp, cells, parts));
        _closureTupleExitPartLabels[label] = parts;
    }

    // Every cell stores each part once, a retain of its own of the stored closure.
    private bool CellsStoreOwnRetains(List<int> cells, int[] parts)
    {
        foreach (int cell in cells)
        {
            foreach (int part in parts)
            {
                List<IrInst.StoreMemOffset> stores = [.. _inst.OfType<IrInst.StoreMemOffset>()
                    .Where(store => store.BasePtr == cell && store.OffsetBytes == part * 8)];
                if (stores.Count != 1 || DefinitionOf(stores[0].Source) is not IrInst.RcDup { RuntimeManaged: true })
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The mask bits of the parts joined to whatever the caller's word already holds.
    private void EmitOrIntoResultHandOverMask(int[] parts)
    {
        long mask = 0;
        foreach (int part in parts)
        {
            mask |= 1L << part;
        }

        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        int addressBitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(addressBitsTemp, TupleResultPartsMaskAddressBits));
        int addressTemp = NewTemp();
        Emit(new IrInst.AndInt(addressTemp, wordTemp, addressBitsTemp));
        int oldTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(oldTemp, addressTemp, 0));
        int bitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitsTemp, mask));
        int newTemp = NewTemp();
        Emit(new IrInst.OrInt(newTemp, oldTemp, bitsTemp));
        Emit(new IrInst.StoreMemOffset(addressTemp, 0, newTemp));
    }

    // When the function is finished: a guard is switched on when the function returns the exit's
    // result as it is and its cells still store their retains.
    private void TurnOnClosureTupleExitGuards()
    {
        if (_closureTupleExitGuards.Count == 0)
        {
            return;
        }

        foreach (ClosureTupleExitGuard guard in _closureTupleExitGuards.Where(guard => ReferenceEquals(guard.Body, _inst)).ToList())
        {
            _closureTupleExitGuards.Remove(guard);
            if (!ReturnsOnly(guard.ResultTemp) || !CellsStoreOwnRetains(guard.Cells, guard.Parts))
            {
                continue;
            }

            int index = _inst.FindIndex(instruction => instruction is IrInst.LoadConstInt constant && constant.Target == guard.GuardTemp);
            if (index >= 0 && _inst[index] is IrInst.LoadConstInt off)
            {
                _inst[index] = off with { Value = 1 };
            }
        }
    }

    private bool ReturnsOnly(int resultTemp)
    {
        List<IrInst.Return> returns = [.. _inst.OfType<IrInst.Return>()];
        return returns.Count > 0 && returns.TrueForAll(ret => ret.Source == resultTemp);
    }

    // A call of a loop function handing its exit tuple's closures over: the request stands until
    // the result's copy takes it.
    private void TakeClosureTupleExitPartsRequest(Expr rootExpr, int argumentCount, int resultTemp, TypeRef resultType)
    {
        _pendingClosureTupleExitParts = null;
        if (!ClosureTupleExitPartsEnabled
            || !IsCountedClosureTupleCallResult(resultType)
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return;
        }

        for (int i = 1; i < argumentCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return;
            }

            label = nextLabel;
        }

        if (ClosureTupleExitParts(label, resultType) is not null
            && TakeTupleResultPartsRequest(resultTemp, withdraw: false) is { } request)
        {
            _pendingClosureTupleExitParts = (resultTemp, request);
        }
    }

    // The request of the result the copy is made of, taken.
    private TupleResultPartsRequest? TakePendingClosureTupleExitParts(int resultTemp)
    {
        if (_pendingClosureTupleExitParts is not { } pending || pending.ResultTemp != resultTemp)
        {
            return null;
        }

        _pendingClosureTupleExitParts = null;
        return pending.Request;
    }

    // A request no copy took is withdrawn, so the callee keeps its references as before.
    private void WithdrawPendingClosureTupleExitParts()
    {
        if (_pendingClosureTupleExitParts is not { } pending)
        {
            return;
        }

        _pendingClosureTupleExitParts = null;
        int index = _inst.FindLastIndex(instruction => instruction is IrInst.LoadConstInt constant && constant.Target == pending.Request.ConstantTemp);
        if (index >= 0 && _inst[index] is IrInst.LoadConstInt constantInstruction)
        {
            _inst[index] = constantInstruction with { Value = 0 };
        }
    }
}
