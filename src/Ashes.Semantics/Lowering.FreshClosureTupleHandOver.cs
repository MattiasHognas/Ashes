using Ashes.Frontend;

namespace Ashes.Semantics;

// A function returning a tuple it built on the reference-counted heap with a closure in it
// (`let make v = let names = .. in (given (x) -> .. names .., names)`), reached through a function
// that returns its own callee's result as it is (`let run f = f(0)`, `run(make)`): `run` cannot say
// what it returns, so its caller took the tuple as an arena value and released nothing of it. The
// caller asks for the whole result, as it does for a constructor holding a closure
// (Lowering.ClosureHolderResult.cs); the function that made the cell answers in the caller's mask,
// and the caller keeps the tuple in an owned slot (GRC_NO_FRESHCLOSURETUPLEHANDOVER).
public sealed partial class Lowering
{
    private static bool FreshClosureTupleHandOverEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHCLOSURETUPLEHANDOVER") is null;

#pragma warning disable MA0005, CA1825 // A distinct instance: the request is recognised by this array.
    private static readonly int[] FreshClosureTupleParts = new int[0];
#pragma warning restore MA0005, CA1825

    private bool TakesFreshClosureTuple(TypeRef resultType)
        => FreshClosureTupleHandOverEnabled
            && ClosureHolderResultRuleEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsSignalEnabled
            && !_inCoroutineBody
            && Prune(resultType) is TypeRef.TTuple tuple
            && !ContainsUnresolvedLayoutType(tuple, [])
            && !HasFreeTypeVariables(tuple)
            && HoldsClosurePart(tuple, 0)
            && IsReleasedClosureTuple(tuple, 0);

    // Every part of such a tuple is a scalar or a value its release releases.
    private bool IsReleasedClosureTuple(TypeRef.TTuple tuple, int depth)
        => depth < MaxReturnedAggregateDepth
            && tuple.Elements.All(element => Prune(element) switch
            {
                TypeRef.TFun or TypeRef.TStr => true,
                TypeRef.TTuple nested => IsReleasedClosureTuple(nested, depth + 1),
                TypeRef part => CanArenaReset(part) || IsKeptOwnerReleasableType(part) || RequestsClosureHolderResult(part),
            });

    // The request of a call for its tuple whole: of a function known to hand a tuple of strings
    // over, or of one that returns what a closure it was given made. The latter is a function whose
    // result type is one of its own type variables; any other makes its result itself, and its
    // caller knows whether it owns it.
    private int[]? WholeTupleRequest(Expr rootExpr, string label, int argumentCount, TypeRef resultType)
        => HandsStringTupleOver(label, resultType) ? WholeStringTupleParts
            : TakesFreshClosureTuple(resultType) && !BuildsItsOwnResult(rootExpr, argumentCount) ? FreshClosureTupleParts
            : null;

    // The same of a callee this lowering cannot name (`pairUp f g = (f(0), g(0))`), unless it is a
    // local function known to hand nothing over.
    private int[]? UnknownCalleeWholeTupleRequest(Expr rootExpr, int argumentCount, TypeRef resultType)
        => TakesFreshClosureTuple(resultType) && !IsLocalCalleeHandingNoClosureOver(rootExpr, argumentCount)
            ? FreshClosureTupleParts
            : null;

    // The tuple this function built, or one a call returned to it as its own
    // (`given (w) -> make(w)`): such a call can carry a request of this function's for the owners
    // behind its result, so its caller's request is answered here and not passed on to it, which
    // would join the addresses of two masks into one. A function handing over the owners its result
    // borrows (Lowering.UnifiedKeptOwners.cs) has answered with them already: a caller gets one
    // answer for a tuple.
    private bool IsFreshClosureTupleResult(string label, int resultTemp, TypeRef resultType)
        => TakesFreshClosureTuple(resultType)
            && !_keptOwnerContracts.ContainsKey(label)
            && (IsFreshRuntimeManagedCell(resultTemp, 0) || IsOwnedCallResult(resultTemp, 0) || IsClosureTupleMadeOwnAtReturn(resultTemp) || IsNormalizedCallTuple(resultTemp));

    // A call of a function that cannot say whether it made its result (`given (n) -> run(make)`,
    // `run f = f(3)`): the tuple is taken over, or copied, and owned on either path. The closure's
    // header says so, which a caller reaching it through `run` does not see: nobody answered in its
    // mask, and it copied the tuple and left this one. Bound by a let first, or one arm of a branch whose
    // other arms own theirs, it is as much the function's, and so is a captured tuple retained for the
    // caller (`given (n) -> r`) (GRC_NO_NORMALIZEDCALLTUPLEANSWER).
    private bool IsNormalizedCallTuple(int resultTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDCALLTUPLEANSWER") is null
            && (IsReturnedNormalizedCallResult(resultTemp) || IsOwnedJoinOfCallResults(resultTemp) || IsRetainedCaptureResult(resultTemp) || IsOwnedJoinOfBuiltTuples(resultTemp, 0));

    // A counted join whose arms are each such a tuple, one the arm built on the counted heap or one
    // retained for the join (`if n == 0 then programs else (made(n), text(i))`), is the function's on
    // every path as a join of calls is (GRC_NO_BUILTTUPLEJOINANSWER).
    private bool IsOwnedJoinOfBuiltTuples(int temp, int depth)
        => Environment.GetEnvironmentVariable("GRC_NO_BUILTTUPLEJOINANSWER") is null
            && depth < 8
            && IsRuntimeManagedResultTemp(temp)
            && DefinitionOf(temp) is IrInst.LoadLocal { Slot: int slot }
            && !IsLoopParameterRead(slot)
            && _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList() is { Count: > 0 } stores
            && stores.Exists(store => !IsNoMatchPlaceholder(store.Source))
            && stores.TrueForAll(store => IsNoMatchPlaceholder(store.Source)
                || IsFreshRuntimeManagedCell(store.Source, depth + 1)
                || EveryJoinedStoreIsAnOwnedCallResult(store.Source, depth + 1)
                || IsOwnedJoinOfBuiltTuples(store.Source, depth + 1));

    // A tuple the return itself made the function's own (a join of an arena tuple with a counted one,
    // `if c then (given (x) -> .., "s") else (counter(n), "s")`, copied or retained there) is owned
    // as a fresh one is: reached through a function returning its callee's result as it is, the
    // caller asked, nobody answered, and it copied the tuple and left the original
    // (GRC_NO_OWNEDCLOSURETUPLECOPYANSWER).
    private bool IsClosureTupleMadeOwnAtReturn(int resultTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDCLOSURETUPLECOPYANSWER") is null
            && IsOwnedClosureHolderResultCopy(resultTemp);

    // The call's result as it is, or read back from the one slot a `let` stored it in.
    private bool IsOwnedCallResult(int temp, int depth)
        => DefinitionOf(temp) switch
        {
            IrInst.CallClosure => IsOwnedRuntimeManagedTemp(temp),
            IrInst.LoadLocal { Slot: int slot } when depth < 4 && !IsLoopParameterRead(slot)
                => _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList() is [IrInst.StoreLocal only]
                    && IsOwnedCallResult(only.Source, depth + 1),
            _ => false,
        };

    // The closure may answer with parts of its tuple instead of the whole: each is a reference of
    // this function's now, kept behind the tuple that holds the part.
    private void KeepClosureTuplePartsHandedOver(int resultTemp, TypeRef resultType, TupleResultPartsRequest request)
    {
        if (!ReferenceEquals(request.Parts, FreshClosureTupleParts) || Prune(resultType) is not TypeRef.TTuple tuple)
        {
            return;
        }

        int maskTemp = EmitHandOverMaskLoad(request.MaskCellTemp);
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            TypeRef part = Prune(tuple.Elements[index]);
            if (CanArenaReset(part))
            {
                continue;
            }

            string keptLabel = NewLabel("closure_tuple_part_not_handed_over");
            EmitJumpUnlessMaskBit(maskTemp, 1L << index, keptLabel);
            int partTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(partTemp, resultTemp, index * 8));
            KeepOwnerBehindArenaValue(partTemp, part, resultTemp);
            Emit(new IrInst.Label(keptLabel));
        }
    }
}
