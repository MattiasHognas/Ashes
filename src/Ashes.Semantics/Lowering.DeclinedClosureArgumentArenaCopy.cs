using Ashes.Frontend;

namespace Ashes.Semantics;

// A fresh reference-counted argument of a call whose result escapes (into the function's result, a
// loop successor or an aggregate that outlives the call) and may keep the argument while holding a
// closure the closure data gate declined: such a result lives in the arena, so a closure in it that
// captured the argument would hold a counted reference nothing ever releases. The caller hands the
// function an arena deep copy instead, made in the call's own arena window where the result's arena
// values are made, and releases the counted original before the call; the closure then keeps the
// arena lifetime with everything it reads (GRC_NO_DECLINEDCLOSUREARGUMENTARENACOPY). A result used
// where the call stands keeps the hand-over, which releases the argument once that use is done.
//
// A closure of an admitted type is the same arena closure until counted data stores it, and only
// that store's copy holds references of its own: a result that escapes some other way (returned
// from a wrapper before a counted list stores it) leaves the argument with the same never-released
// owned slot. Such a call copies the argument too, unless the call's consumer itself asks for a
// counted representation (GRC_NO_ADMITTEDCLOSUREARGUMENTARENACOPY); the store's copy then reads the
// arena copy into counted memory.
public sealed partial class Lowering
{
    private static bool DeclinedClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCLOSUREARGUMENTARENACOPY") is null;

    private static bool AdmittedClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ADMITTEDCLOSUREARGUMENTARENACOPY") is null;

    // A result that is itself such a closure (`renderer(makeCases(n))(env)` returning `given (p) ->
    // render(expanded)`) keeps the argument the same way: the caller holding the fresh argument in
    // an owned slot cannot release it behind a closure result whose reach it does not know. The
    // argument is copied as for a result holding the closure (GRC_NO_CLOSURERESULTARGUMENTARENACOPY).
    private static bool ClosureResultArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURERESULTARGUMENTARENACOPY") is null;

    // A result that can hold no closure keeps the argument only as data, which the hand-over already
    // settles: closure-free values, and foreign handles, which are words no Ashes closure hides in
    // (HoldsNoArenaClosure). Taking a map of handles for a possible closure holder copied the whole
    // map into the arena at every insertion, and the next constructor copied it back
    // (GRC_NO_HANDLERESULTKEEPSNOARGUMENT).
    private bool ResultKeepsNoArgumentThroughClosure(TypeRef resultType)
        => ResultCopyHoldsNoClosure(resultType, new HashSet<string>(StringComparer.Ordinal))
            || (Environment.GetEnvironmentVariable("GRC_NO_HANDLERESULTKEEPSNOARGUMENT") is null
                && HoldsNoArenaClosure(resultType, new HashSet<string>(StringComparer.Ordinal)));

    // The copy costs the argument's whole size at every call, so it is made only for a result known
    // to hold a closure: the closure result itself, or a resolved type with a closure part. A result
    // type not known yet (a call inside a recursive group still being inferred, where every loop
    // step is one) is no evidence of a closure: the argument keeps the hand-over or its owner, as
    // for a closure-free result. Copying the list still to walk and the loop state of such a group
    // at every step was quadratic in time and arena memory (GRC_NO_ARGUMENTCOPYNEEDSKNOWNCLOSURERESULT).
    private bool ResultIsKnownToHoldClosure(TypeRef finalResultType)
        => Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTCOPYNEEDSKNOWNCLOSURERESULT") is not null
            || ResultTypeMayHoldClosure(finalResultType, new HashSet<string>(StringComparer.Ordinal));

    // A call that gives a known function fewer arguments than it declares runs no body: its closure
    // result is the partial application, whose captures the closure machinery owns, not a closure
    // of unknown reach made by the callee. A piped loop step (`state |> step(context)(rest)`) is such
    // a call at every iteration; copying its arguments made each step cost the size of the context
    // and of the list still to walk (GRC_NO_PARTIALAPPLICATIONKEEPSARGUMENTS).
    private bool IsPartialApplicationOfKnownFunction(Expr rootExpr, int argumentCount)
        => Environment.GetEnvironmentVariable("GRC_NO_PARTIALAPPLICATIONKEEPSARGUMENTS") is null
            && TryResolveKnownFunctionLabel(rootExpr, out string label)
            && GetOwnershipSummaryForLabel(label) is { } summary
            && argumentCount < summary.Parameters.Count;

    // The request of the call whose arguments are being applied.
    private LoweredValueRequest? _appliedCallRequest;

    private LoweredValueRequest? EnterCallResultTransfers(LoweredValueRequest request)
    {
        LoweredValueRequest? outer = _appliedCallRequest;
        _appliedCallRequest = request;
        return outer;
    }

    // Leaving a general call: the refresh let it noted is spent, and the enclosing call's request returns.
    private void LeaveCallResultTransfers(LoweredValueRequest? outer)
    {
        _pendingRefreshLet = null;
        _appliedCallRequest = outer;
    }

    private int CopyArgumentKeptByDeclinedClosureResult(
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        TypeRef finalResultType,
        bool partialApplication,
        Expr.Call call)
    {
        _arenaCopiedClosureArguments.Remove(argument);
        if (PassesArgumentOfCopiedResultCall(call, argument))
        {
            return argumentTemp;
        }

        if (IsEscapingLetDeclinedClosureCall(call, argument, argumentTemp, argumentType, finalResultType))
        {
            return CopyEscapingLetArgument((Expr.Var)argument, argumentTemp, argumentType);
        }

        if (TryCopyFreshArgumentOfAggregateHeldClosure(call, argument, argumentTemp, argumentType, finalResultType, out int freshCopy)
            || TryCopyEvidenceClosureArgument(argumentTemp, argumentType, finalResultType, out freshCopy))
        {
            return freshCopy;
        }

        GeneralRcOwnedSlot? ownedSlot = OwnedSlotOfCallArgument(argument, argumentTemp);
        if (DeclinedClosureArgumentArenaCopyEnabled
            && (_appliedCallRequest is not { TransfersRuntimeManagedChildren: true } || (_tcoCtx is not null && ScalarBuiltLoopLetArgumentCopyEnabled))
            && TryCopyScalarBuiltLetArgument(argument, argumentTemp, argumentType, finalResultType, out int scalarBuiltCopy))
        {
            return scalarBuiltCopy;
        }

        if (TryCopyClosureOwnersOfTupleArgument(argument, argumentTemp, finalResultType, out int tupleCopy)
            || TryCopyCountedTupleOfClosures(argument, argumentTemp, argumentType, finalResultType, out tupleCopy)
            || TryCopyClosureArgumentOfArenaAggregateCall(argument, argumentTemp, argumentType, (finalResultType, partialApplication), out tupleCopy))
        {
            return tupleCopy;
        }

        if (!DeclinedClosureArgumentArenaCopyEnabled
            || !GeneralRcEnabled
            || _appliedCallRequest is not { TransfersRuntimeManagedChildren: true } callRequest
            || !ArgumentArenaCopySharesNothing(Prune(argumentType))
            || !ResultIsKnownToHoldClosure(finalResultType)
            || (Prune(finalResultType) is TypeRef.TFun && (!ClosureResultArgumentArenaCopyEnabled || partialApplication))
            || ResultKeepsNoArgumentThroughClosure(finalResultType)
            || (CountedResultOwnsItsClosures(finalResultType, new HashSet<string>(StringComparer.Ordinal))
                && (!AdmittedClosureArgumentArenaCopyEnabled || callRequest.RuntimeRepresentation != LoweredValueRuntimeRepresentation.None)))
        {
            return argumentTemp;
        }

        if (!IsFreshRuntimeArgument(argument, argumentTemp) && ownedSlot is null)
        {
            return CopyBorrowedArgumentKeptByDeclinedClosureResult(argument, argumentTemp, argumentType);
        }

        if (ownedSlot is not null)
        {
            return CopyOwnedSlotArgument(argumentTemp, Prune(argumentType), ownedSlot);
        }

        int arenaCopyTemp = EmitSharesNothingArenaCopy(argumentTemp, Prune(argumentType));
        EmitRuntimeManagedChildDrop(argumentTemp, Prune(argumentType));
        return arenaCopyTemp;
    }

    // A call's result the caller keeps in an owned slot and passes on (`mk n = renderer(makeCases(n))
    // (env)` loads the slot): fresh as well, but released by the slot at the function's exit.
    private GeneralRcOwnedSlot? OwnedSlotOfCallArgument(Expr argument, int argumentTemp)
        => ClosureResultArgumentArenaCopyEnabled
            && argument is Expr.Call
            && DefinitionOf(argumentTemp) is IrInst.LoadLocal { Slot: int slot }
                ? _generalRcOwnedSlots.Find(owned => owned.Slot == slot && !owned.Predecessor && (owned.Loop is null || LoopSlotArgumentCopyAdmitted(owned)))
                : null;

    // The slot's value, when counted, is passed as its arena copy and released, the slot cleared so
    // its release at the exit finds nothing; an arena value is passed as it is.
    private int CopyOwnedSlotArgument(int argumentTemp, TypeRef type, GeneralRcOwnedSlot owned)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, argumentTemp));
        string doneLabel = NewLabel("rc_owned_argument_arena_copy_done");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, argumentTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, argumentTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.StoreLocal(resultSlot, owned.Loop is null ? EmitSharesNothingArenaCopy(argumentTemp, type) : EmitLoopSlotArgumentCopy(argumentTemp, type)));
        EmitRuntimeManagedChildDrop(argumentTemp, type);
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // One notion of a complete copy for every arena demotion: the deep copy's own cases, and under
    // the closure-result rule's switch every value whose arena copy shares nothing with it
    // (ArenaCopySharesNothingValue: a recursive named type through its own copier).
    private bool ArgumentArenaCopySharesNothing(TypeRef type)
        => ArenaDeepCopyCoversValue(type) || (ClosureResultArgumentArenaCopyEnabled && ArenaCopySharesNothingValue(type));

    // The result type left once every remaining argument of the call is applied. Each step reads
    // through the inference variable standing for the rest of the arrow: inside a recursive group
    // the callee's type is still `argument -> t` with `t` bound to the remaining arrow, and stopping
    // there took the intermediate function for the call's result, a closure
    // (GRC_NO_FINALRESULTTYPERESOLVED).
    private TypeRef FinalCallResultType(TypeRef.TFun applied, int remainingArguments)
    {
        bool resolve = Environment.GetEnvironmentVariable("GRC_NO_FINALRESULTTYPERESOLVED") is null;
        TypeRef result = resolve ? Prune(applied.Ret) : applied.Ret;
        for (int index = 0; index < remainingArguments && result is TypeRef.TFun next; index++)
        {
            result = resolve ? Prune(next.Ret) : next.Ret;
        }

        return result;
    }

    // A value whose arena deep copy shares nothing with the original: strings and bytes, lists the
    // copy-out primitives or a synthesized copier clone with every head, and tuples and
    // constructors of such parts. A closure, a big integer or a resource would stay shallow.
    private bool ArenaDeepCopyCoversValue(TypeRef type)
        => type switch
        {
            TypeRef.TStr or TypeRef.TBytes => true,
            TypeRef.TList list => ArenaDeepCopyCoversElement(Prune(list.Element)),
            TypeRef.TTuple tuple => tuple.Elements.All(element => ArenaDeepCopyCoversElement(Prune(element))),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && !ContainsFunctionOrBigInt(named, new HashSet<string>(StringComparer.Ordinal))
                && IsDeepCopyOutSafeType(named),
            _ => false,
        };

    private bool ArenaDeepCopyCoversElement(TypeRef element)
        => CanArenaReset(element)
            || element is TypeRef.TList inner && CanArenaReset(Prune(inner.Element))
            || ArenaDeepCopyCoversValue(element) && (element is TypeRef.TStr || IsDeepCopyOutSafeType(element));

    private bool ContainsFunctionOrBigInt(TypeRef type, HashSet<string> visiting)
        => visiting.Count == 0
            ? RememberedTypeAnswer(TypeQuestion.ContainsFunctionOrBigInt, type, static (lowering, asked) =>
                lowering.WalkContainsFunctionOrBigInt(asked, new HashSet<string>(StringComparer.Ordinal)))
            : WalkContainsFunctionOrBigInt(type, visiting);

    private bool WalkContainsFunctionOrBigInt(TypeRef type, HashSet<string> visiting)
        => Prune(type) switch
        {
            TypeRef.TFun or TypeRef.TBigInt or TypeRef.TVar or TypeRef.TTypeParam => true,
            TypeRef.TList list => ContainsFunctionOrBigInt(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => ContainsFunctionOrBigInt(element, visiting)),
            TypeRef.TNamedType named => BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                || IsNonRegularRecursiveType(named)
                || visiting.Add(Pretty(named))
                    && named.Symbol.Constructors.Any(constructor => Enumerable.Range(0, constructor.Arity).Any(index =>
                        ContainsFunctionOrBigInt(InstantiateConstructorParameterType(constructor, index, named), visiting))),
            _ => false,
        };
}
