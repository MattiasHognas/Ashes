using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop called with an arena list copies it onto the reference-counted heap at its entry, and its
// exit releases that copy. A closure the loop returns over a name matched out of the list (`x ::
// tail -> given (k) -> k + size(tail)`), bare or inside an arena constructor, tuple or list, stores
// the name's value without a reference, so the release freed what the closure still read. The body
// is lowered before the loop's parameters are placed, so the capture is settled at the exit: when
// the function alone holds the parameter the value was read from, the closure stores an arena copy
// of it, and when the caller holds it too, as it does an argument on the counted heap, the value is
// stored as it is (GRC_NO_LOOPEXITCLOSURECAPTURE).
//
// A result that can hold a closure and still reaches the parameter another way (a closure made
// before the loop decides to go on, a call over a matched part) keeps a parameter the function
// alone holds instead of releasing it.
public sealed partial class Lowering
{
    private static bool LoopExitClosureCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITCLOSURECAPTURE") is null;

    private readonly record struct LoopExitClosureCapture(TcoContext Tco, int CaptureTemp, TypeRef Type);

    private readonly List<LoopExitClosureCapture> _loopExitClosureCaptures = [];

    // The closure literals of each loop's exits.
    private readonly Dictionary<TcoContext, HashSet<Expr.Lambda>> _loopExitClosures = new(ReferenceEqualityComparer.Instance);

    // The parameters whose exit release, not emitted yet, keeps a value the function alone holds.
    private HashSet<int> _loopExitParametersKept = [];

    // A capture an arena closure is about to store as it is.
    private void NoteLoopExitClosureCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request)
    {
        if (!LoopExitClosureCaptureEnabled
            || !ArmClosureRulesApply
            || _inCoroutineBody
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || _tcoCtx is not { Body: { } body } tco
            || Lookup(capture) is not Binding.Local { Type: var type })
        {
            return;
        }

        if (!_loopExitClosures.TryGetValue(tco, out HashSet<Expr.Lambda>? closures))
        {
            closures = new HashSet<Expr.Lambda>(ReferenceEqualityComparer.Instance);
            CollectLoopExitClosures(body, tco.SelfName, closures);
            _loopExitClosures[tco] = closures;
        }

        if (closures.Contains(lambda))
        {
            _loopExitClosureCaptures.Add(new LoopExitClosureCapture(tco, captureTemp, type));
        }
    }

    // A capture stored as a complete copy: the closure names nothing the captured value was built
    // from. Taken as reading it, a chain of closures over a record of the loop's parameter (`let
    // context = Context(registry, i) in drive(fresh(i))(given (k) -> .. context ..)`) reached the
    // parameter, and the exit kept its last value (GRC_NO_COMPLETECAPTURECOPY).
    private void NoteCompleteCaptureCopy(int copyStart, int captureTemp, TypeRef captureType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COMPLETECAPTURECOPY") is null
            && GeneralRcEnabled
            && !ContainsUnresolvedLayoutType(Prune(captureType), [])
            && EmitDeepCopyIsComplete(captureType))
        {
            NoteCopierCallsResultIndependent(copyStart, captureTemp);
        }
    }

    // Every closure literal of a part of the body that does not go on: such a part runs once, so a
    // copy made there is made once for the whole loop.
    private static void CollectLoopExitClosures(Expr expression, string selfName, HashSet<Expr.Lambda> closures)
    {
        if (!CallsLoop(expression, selfName))
        {
            CollectClosureLiterals(expression, closures);
            return;
        }

        switch (expression)
        {
            case Expr.If conditional:
                CollectLoopExitClosures(conditional.Then, selfName, closures);
                CollectLoopExitClosures(conditional.Else, selfName, closures);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectLoopExitClosures(matchCase.Body, selfName, closures);
                }

                break;
            case Expr.Let let:
                CollectLoopExitClosures(let.Body, selfName, closures);
                break;
            case Expr.LetRecursive recursive:
                CollectLoopExitClosures(recursive.Body, selfName, closures);
                break;
            case Expr.LetResult result:
                CollectLoopExitClosures(result.Body, selfName, closures);
                break;
        }
    }

    private static bool CallsLoop(Expr expression, string selfName)
        => expression is Expr.Var variable && string.Equals(variable.Name, selfName, StringComparison.Ordinal)
            || BinderScanChildren(expression).Any(child => CallsLoop(child, selfName));

    private static void CollectClosureLiterals(Expr expression, HashSet<Expr.Lambda> closures)
    {
        if (expression is Expr.Lambda lambda)
        {
            closures.Add(lambda);
            return;
        }

        foreach (Expr child in BinderScanChildren(expression))
        {
            CollectClosureLiterals(child, closures);
        }
    }

    // At the loop's exit, its parameters placed: the noted captures settled, and the parameters to
    // keep when the function alone holds them.
    private HashSet<int> SettleLoopExitClosureCaptures(TcoContext tco, int bodyTemp, TypeRef resultType)
    {
        _loopExitClosures.Remove(tco);
        List<int> parameters = [.. tco.RuntimeManagedSlotsInOrder.Where(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))];
        List<LoopExitClosureCapture> captures = _loopExitClosureCaptures.FindAll(capture => ReferenceEquals(capture.Tco, tco));
        _loopExitClosureCaptures.RemoveAll(capture => ReferenceEquals(capture.Tco, tco));
        if (!LoopExitClosureCaptureEnabled || !ArmClosureRulesApply || _inCoroutineBody || parameters.Count == 0)
        {
            return [];
        }

        HashSet<int> independentTemps = [];
        foreach (LoopExitClosureCapture capture in captures)
        {
            if (IsRetainedByCopiedClosure(capture, bodyTemp))
            {
                _ = independentTemps.Add(capture.CaptureTemp);
                continue;
            }

            HashSet<int> reached = LocalSlotsReachingTemp(capture.CaptureTemp);
            List<int> sources = parameters.FindAll(reached.Contains);
            if (sources.Count > 0)
            {
                CopyLoopExitClosureCapture(capture, sources, independentTemps);
            }
        }

        AddReferencesKeptBesideLoop(tco, independentTemps);
        return ParametersReachedThroughArenaClosures(bodyTemp, resultType, parameters, independentTemps);
    }

    // A closure a loop makes before it decides to go on (`let read = given (k) -> .. tail in if n == 0
    // then read else early(tail)(n - 1)`), or data holding one, borrows a counted parameter the exit
    // then keeps for nobody. When the closure's type is admitted to counted data the result is copied
    // onto the counted heap instead, as it is behind an owned value of a function without a loop
    // (OwnAdmittedClosureResult): the copy holds references of its own, the caller owns it, and the
    // parameter is released. A capture the exit settles itself needs no copy of the result
    // (GRC_NO_LOOPEXITADMITTEDRESULTCOPY).
    private int OwnClosureResultOverLoopParameter(TcoContext? tco, int bodyTemp, TypeRef resultType)
    {
        if (tco is null
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITADMITTEDRESULTCOPY") is not null
            || !LoopExitClosureCaptureEnabled
            || !AdmittedClosureResultCopyEnabled
            || _inCoroutineBody
            || IsRuntimeManagedResultTemp(bodyTemp)
            || !IsAdmittedClosureResultType(resultType))
        {
            return -1;
        }

        List<int> parameters = [.. tco.RuntimeManagedSlotsInOrder.Where(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))];
        HashSet<int> settledTemps = [.. _loopExitClosureCaptures.Where(capture => ReferenceEquals(capture.Tco, tco) && IsSettledAtLoopExit(capture)).Select(capture => capture.CaptureTemp)];
        AddReferencesKeptBesideLoop(tco, settledTemps);
        if (parameters.Count == 0
            || (!HolderResultStoresCountedParameters(bodyTemp, resultType, tco)
                && ParametersReachedThroughArenaClosures(bodyTemp, resultType, parameters, settledTemps).Count == 0))
        {
            return -1;
        }

        if (Prune(resultType) is not TypeRef.TFun)
        {
            SettleReferencesOfCopiedExitCells(bodyTemp, tco);
            NoteCopiedClosureEnvironments(bodyTemp, resultType, tco);
        }

        return EmitAdmittedClosureResultCopy(bodyTemp, resultType);
    }

    // A chain of successor closures reads a parameter's earlier values through its cells, whose
    // references are kept on a list beside the loop and handed on with the chain
    // (Lowering.SuccessorClosureCellOwners.cs): the parameter's own release leaves them, so the chain
    // does not hold it back (GRC_NO_LOOPEXITKEPTREFERENCES).
    private void AddReferencesKeptBesideLoop(TcoContext tco, HashSet<int> independentTemps)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITKEPTREFERENCES") is null)
        {
            independentTemps.UnionWith(_pendingTcoResets.Values
                .Where(reset => ReferenceEquals(reset.Tco, tco))
                .SelectMany(reset => reset.SuccessorClosureCellOwners.Values)
                .SelectMany(kept => kept.Select(retain => retain.Temp)));
        }
    }

    // A capture the exit can store no arena copy of (a list of closures, `given (u) -> .. length(fs)`
    // over the loop's own closure list) is not settled there: taken as settled, the result was not
    // copied, the exit kept the parameter the function alone held, and nobody released it
    // (GRC_NO_UNSETTLEDLOOPEXITCAPTURE). So is a captured closure: whether it has an arena copy is
    // known only when the program runs, by its label (`cl s = given (u) -> s` over a text has none),
    // and one without was retained for the arena closure (GRC_NO_UNSETTLEDEXITCLOSURECAPTURE).
    private bool IsSettledAtLoopExit(LoopExitClosureCapture capture)
        => Environment.GetEnvironmentVariable("GRC_NO_UNSETTLEDLOOPEXITCAPTURE") is not null
            || CanArenaReset(Prune(capture.Type))
            || (HasArenaCopyForLoopExit(Prune(capture.Type))
                && (Prune(capture.Type) is not TypeRef.TFun || Environment.GetEnvironmentVariable("GRC_NO_UNSETTLEDEXITCLOSURECAPTURE") is not null));

    private bool HasArenaCopyForLoopExit(TypeRef type)
        => !ContainsUnresolvedLayoutType(type, [])
            && (type is TypeRef.TFun
                ? ArenaClosureTwinEnabled && !HasFreeTypeVariables(type)
                : ArenaDeepCopyCoversValue(type) || ArenaCopySharesNothingValue(type));

    private void CopyLoopExitClosureCapture(LoopExitClosureCapture capture, List<int> parameters, HashSet<int> independentTemps)
    {
        TypeRef type = Prune(capture.Type);
        if (CanArenaReset(type) || !HasArenaCopyForLoopExit(type))
        {
            return;
        }

        for (int index = _inst.Count - 1; index >= 0; index--)
        {
            if (_inst[index] is not IrInst.StoreMemOffset store
                || store.Source != capture.CaptureTemp
                || DefinitionOf(store.BasePtr) is not IrInst.Alloc { RuntimeManaged: false })
            {
                continue;
            }

            int storedTemp = -1;
            InsertEmitted(index, () => storedTemp = EmitCopyWhenSoleHolder(capture.CaptureTemp, type, parameters));
            int storeIndex = _inst.FindIndex(instruction => ReferenceEquals(instruction, store));
            _inst[storeIndex] = store with { Source = storedTemp };
            independentTemps.Add(storedTemp);
        }
    }

    // The value itself while every parameter it was read from is held by the caller too, and its
    // arena copy otherwise.
    private int EmitCopyWhenSoleHolder(int valueTemp, TypeRef type, List<int> parameters)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, valueTemp));
        string doneLabel = NewLabel("loop_exit_capture_done");
        string copyLabel = NewLabel("loop_exit_capture_copy");
        foreach (int parameter in parameters)
        {
            string sharedLabel = NewLabel("loop_exit_capture_shared");
            int parameterTemp = NewTemp();
            Emit(new IrInst.LoadLocal(parameterTemp, parameter));
            EmitSkipUnlessReferenceCounted(parameterTemp, sharedLabel);
            int uniqueTemp = NewTemp();
            Emit(new IrInst.RcIsUnique(uniqueTemp, parameterTemp));
            Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
            Emit(new IrInst.Jump(copyLabel));
            Emit(new IrInst.Label(sharedLabel));
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitOwnedSlotCaptureArenaCopy(valueTemp, type)));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // The parameters an arena closure in the result, or a call it holds the result of, was still
    // built from. A result holding references of its own reaches none.
    private HashSet<int> ParametersReachedThroughArenaClosures(int bodyTemp, TypeRef resultType, List<int> parameters, HashSet<int> independentTemps)
    {
        TypeRef type = Prune(resultType);
        if (bodyTemp == _generalRcIndependentResultTemp
            || ResultOfFunctionBeingLoweredReadsNoArgument()
            || ContainsUnresolvedLayoutType(type, [])
            || HoldsNoArenaClosure(type, new HashSet<string>(StringComparer.Ordinal)))
        {
            return [];
        }

        HashSet<int> ownedTexts = [];
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.CopyOutClosure or IrInst.CopyOutArena or IrInst.CopyOutList)
            {
                independentTemps.UnionWith(StateMachineTransform.GetDefinedTemps(instruction));
                AddOwnedTextSource(instruction, ownedTexts);
            }
        }

        AddDemotedClosureCaptures(independentTemps);
        AddTextsClosuresAnswered(ownedTexts, independentTemps);

        // A counted parameter holds references of its own: what an earlier iteration built its value
        // from is no part of the result.
        HashSet<int> visited = [];
        _ = LocalSlotsReachingTemps([bodyTemp], independentSlots: [.. parameters], independentTemps: independentTemps, visitedTemps: visited);
        visited.ExceptWith(independentTemps);
        List<int> builders = [];
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.MakeClosure { RuntimeManaged: false, EnvSizeBytes: > 0 } closure && visited.Contains(closure.Target))
            {
                builders.Add(closure.Target);
            }
            else if (instruction is IrInst.CallClosure call && visited.Contains(call.Target) && !ownedTexts.Contains(call.Target))
            {
                builders.Add(call.Target);
            }
        }

        HashSet<int> reached = builders.Count == 0 ? [] : LocalSlotsReachingTemps(builders, independentTemps: independentTemps);
        reached.IntersectWith(parameters);
        return reached;
    }

    // A text the loop's closure parameter answered (`let s = st(Unit) in given (u) -> s` at the exit)
    // is the callee's own counted result or a counted copy made behind the call, and points at
    // nothing: a result holding it does not reach the parameter. Taken as reaching it, the exit kept a
    // closure the function alone held (GRC_NO_LOOPEXITTEXTCALLRESULT). The copy behind the call names
    // the call's result as its source; the sources are collected once for the body.
    private static void AddOwnedTextSource(IrInst instruction, HashSet<int> ownedTexts)
    {
        if (instruction is IrInst.CopyOutArena { RuntimeManaged: true, StaticSizeBytes: -1, DeferredElementType: null } copy
            && Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITTEXTCALLRESULT") is null)
        {
            ownedTexts.Add(copy.SrcTemp);
        }
    }

    // Such a text handed to a call whose result the exit answers (`cl(st(Unit))`) leads that call's
    // result to the text alone, not to the closure that answered it (GRC_NO_LOOPEXITTEXTBEHINDCALL).
    private void AddTextsClosuresAnswered(HashSet<int> ownedTexts, HashSet<int> independentTemps)
    {
        if (ownedTexts.Count == 0 || Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITTEXTBEHINDCALL") is not null)
        {
            return;
        }

        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.CallClosure call && ownedTexts.Contains(call.Target))
            {
                independentTemps.Add(call.Target);
            }
        }
    }

    // A counted closure parameter an arena closure captures (`go(i - 1)(next)(given (u) -> a(u) + w(u))`
    // beside a declining thunk) is stored as its arena copy, or with a reference of its own when its
    // label has no copy (EmitDemotedClosureArenaCopy): either way the stored value does not need the
    // parameter. Taken as reading it, the exit kept a parameter the function alone held, a closure
    // with all it captures per call (GRC_NO_LOOPEXITDEMOTEDCAPTURE).
    private void AddDemotedClosureCaptures(HashSet<int> independentTemps)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITDEMOTEDCAPTURE") is not null)
        {
            return;
        }

        Dictionary<int, int> joins = CopiedClosureJoins();
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.LoadLocal load && joins.ContainsKey(load.Slot))
            {
                independentTemps.Add(load.Target);
            }
        }
    }

    // A result holding what the function's own call returned (`(given (u) -> .. s) :: go(n - 1)(Some(s))`)
    // reaches the parameter through that call's arguments alone. When every closure the function
    // builds owns its captures, no step of the recursion returns one over an argument, and the
    // parameter is released (GRC_NO_LOOPEXITSELFCALLRESULT). Asked with the whole body lowered.
    private bool ResultOfFunctionBeingLoweredReadsNoArgument()
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITSELFCALLRESULT") is null
            && SelfCallResultOwnsCapturesEnabled
            && FunctionBeingLowered() is { } function
            && ResultReadsNoArgument(function.Body, function, [], 0);

    // The function's result when a counted one reads no parameter, else -1.
    private int _loopExitCountedResultTemp = -1;

    // A list, pair or constructor on the counted heap (`x :: append(rest)(ys)`) points at no arena
    // value, and a counted closure of an admitted type owns every capture: such a result reads no
    // parameter. The function's own copy of a list parameter has no other holder, so kept at the exit
    // it was released by nobody (GRC_NO_LOOPEXITCOUNTEDRESULT). A closure that is the result itself
    // may be a word for word copy, and is not judged here.
    private void NoteLoopExitCountedResult(int resultTemp, TypeRef resultType)
    {
        _loopExitCountedResultTemp = -1;
        TypeRef type = Prune(resultType);
        if (_loopExitParametersKept.Count == 0
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITCOUNTEDRESULT") is not null
            || type is not (TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType)
            || ContainsUnresolvedLayoutType(type, []))
        {
            return;
        }

        List<TypeRef> functions = [];
        AddFunctionPartTypes(type, functions, new HashSet<string>(StringComparer.Ordinal));
        if (functions.TrueForAll(IsClosureTypeAdmitted))
        {
            _loopExitCountedResultTemp = resultTemp;
        }
    }

    // Around the exit's release of such a parameter: a value the function alone holds is kept, unless
    // the result is empty or counted.
    private void EmitUnlessSoleHolder(int parameterTemp, Action release)
    {
        string releaseLabel = NewLabel("loop_exit_parameter_released");
        string keptLabel = NewLabel("loop_exit_parameter_kept");
        if (_loopExitCountedResultTemp >= 0)
        {
            string readsLabel = NewLabel("loop_exit_result_in_arena");
            EmitSkipUnlessPresent(_loopExitCountedResultTemp, releaseLabel);
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, _loopExitCountedResultTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, readsLabel));
            Emit(new IrInst.Jump(releaseLabel));
            Emit(new IrInst.Label(readsLabel));
        }

        EmitSkipUnlessReferenceCounted(parameterTemp, releaseLabel);
        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, parameterTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, releaseLabel));
        Emit(new IrInst.Jump(keptLabel));
        Emit(new IrInst.Label(releaseLabel));
        release();
        Emit(new IrInst.Label(keptLabel));
    }
}
