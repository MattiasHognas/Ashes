using Ashes.Frontend;

namespace Ashes.Semantics;

// A generic function applying a closure it cannot name to one argument (`let pairS t u = (t(Unit),
// u(Unit))`) asks for the result as an arena value, since it does not know the type. A function whose
// result is a counted list of closures, or a cell holding one, has no arena copy of it to answer with:
// it returned the counted value, and nobody released it. The generic function hands its caller's
// list of owners on with that call, as it does with a call of several arguments
// (Lowering.UnknownStageOwner.cs), and the function returning such a value pushes an owner of it onto
// the list: the caller, which knows what its own result reaches, releases it
// (GRC_NO_OWNEDRESULTTOUNKNOWNCALLER).
public sealed partial class Lowering
{
    private static bool OwnedResultToUnknownCallerEnabled
        => UnknownStageArgumentOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_OWNEDRESULTTOUNKNOWNCALLER") is null;

    private bool HandsOwnersToSingleApplication(Expr rootExpr)
        => OwnedResultToUnknownCallerEnabled && !TryResolveKnownFunctionLabel(rootExpr, out _);

    // The result last pushed: a function answers for its result once.
    private (List<IrInst>? Body, int Temp) _pushedResult;

    // The counted closure a function made itself for its result (HandOverFreshClosureResult).
    private (List<IrInst>? Body, int Temp) _freshClosureResult;

    // A closure, or a value holding one in any of its parts (`(mapS(adder)(xs), 5)`), that the function
    // copied onto the counted heap for its caller, as it is returned: a closure returned as its
    // arena copy is not counted and is not pushed.
    private void PushOwnedCopyToUnknownCaller(int ownedTemp, int returnedTemp, TypeRef resultType)
    {
        TypeRef type = Prune(resultType);
        bool fresh = ReferenceEquals(_freshClosureResult.Body, _inst) && _freshClosureResult.Temp == ownedTemp;
        if ((fresh || ownedTemp == _generalRcIndependentResultTemp || IsCountedResultBuiltHere(ownedTemp))
            && IsRuntimeManagedResultTemp(ownedTemp)
            && (type is TypeRef.TFun || HoldsClosurePart(type, 0)))
        {
            PushOwnedResultToUnknownCaller(returnedTemp, resultType);
        }
    }

    // A result whose cells the function built on the counted heap itself, their parts being counted
    // already (`[mapS(adder)(xs), mapS(adder)(ys)]`), needs no copy at the return and is as much its
    // own as a copy would be. So is a join every arm of which was given a reference of its own
    // (GRC_NO_BUILTRESULTTOUNKNOWNCALLER).
    private bool IsCountedResultBuiltHere(int resultTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_BUILTRESULTTOUNKNOWNCALLER") is null
            && (IsFreshRuntimeManagedCell(resultTemp, 0) || IsNormalizedJoinTemp(resultTemp));

    // At the return of a counted result the function owns, beside its answer to a caller asking for
    // the whole of it: that caller takes it over itself, and one that passes a list without asking
    // for an arena result knows the type and releases the result as a counted one.
    private void PushOwnedResultToUnknownCaller(int resultTemp, TypeRef resultType)
    {
        if (!OwnedResultToUnknownCallerEnabled
            || _inCoroutineBody
            || ContainsUnresolvedLayoutType(Prune(resultType), [])
            || (ReferenceEquals(_pushedResult.Body, _inst) && _pushedResult.Temp == resultTemp))
        {
            return;
        }

        _pushedResult = (_inst, resultTemp);
        Emit(new IrInst.LoadConstInt(NewTemp(), 0));
        _ownedResultPushSites[_inst[^1]] = (resultTemp, resultType);
    }

    // The returns that may push, by the instruction marking where. Whether the program has a caller
    // asking for owners, and whether the function's closure reaches a call that does not name it, is
    // known once the whole program is lowered.
    private readonly Dictionary<IrInst, (int ResultTemp, TypeRef ResultType)> _ownedResultPushSites = new(ReferenceEqualityComparer.Instance);

    // A call of the program asked for the owners behind an unknown stage: no other word holds the bit.
    private bool _asksForUnknownStageOwners;

    // With the program lowered, the push written at each marked return a call can ask at.
    private IrProgram WithAskedOwnedResultPushes(IrProgram program)
    {
        AssertOneCellPerOwnershipWord(program);
        if (!_asksForUnknownStageOwners || _ownedResultPushSites.Count == 0 || _diag.StructuredErrors.Count > 0)
        {
            return program;
        }

        HashSet<string> named = CollectCalleeOnlyClosureLabels(program);
        int functions = _funcs.Count;
        for (int index = 0; index < functions; index++)
        {
            if (!named.Contains(_funcs[index].Label))
            {
                _funcs[index] = WithOwnedResultPushes(_funcs[index]);
            }
        }

        return program;
    }

    private IrFunction WithOwnedResultPushes(IrFunction function)
    {
        for (int index = function.Instructions.Count - 1; index >= 0; index--)
        {
            if (!_ownedResultPushSites.TryGetValue(function.Instructions[index], out (int ResultTemp, TypeRef ResultType) site))
            {
                continue;
            }

            SynthesizedBodyState saved = BeginSynthesizedBody();
            _nextTempSlot = function.TempCount;
            _nextLocalSlot = function.LocalCount;
            EmitOwnedResultPush(site.ResultTemp, site.ResultType);
            List<IrInst> push = [.. _inst];
            function = function with { TempCount = _nextTempSlot, LocalCount = _nextLocalSlot };
            RestoreEnclosingBodyState(saved);
            function.Instructions.RemoveAt(index);
            function.Instructions.InsertRange(index, push);
        }

        return function;
    }

    private void EmitOwnedResultPush(int resultTemp, TypeRef resultType)
    {
        string skipLabel = NewLabel("owned_result_not_pushed");
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        EmitJumpUnlessMaskBit(wordTemp, UnknownStageOwnersRequestBit, skipLabel);
        EmitJumpUnlessMaskBit(wordTemp, ArenaResultRequestBit, skipLabel);
        string pushLabel = NewLabel("owned_result_pushed");
        EmitJumpUnlessMaskBit(wordTemp, TupleResultPartsRequestBit, pushLabel);
        Emit(new IrInst.Jump(skipLabel));
        Emit(new IrInst.Label(pushLabel));
        EmitSkipUnlessReferenceCounted(resultTemp, skipLabel);
        EmitUnknownOwnerPush(EmitOwningClosure(resultTemp, resultType));
        Emit(new IrInst.Label(skipLabel));
    }
}
