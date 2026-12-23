using Ashes.Frontend;

namespace Ashes.Semantics;

// The arms WithCountedMatchArmClosures cannot make counted as a whole: a closure among them captures
// a closure of a type the closure data gate declines (`given (u) -> g(headOr(x)(rest))`, `g` a
// parameter), stands beside an arm that is a call, or captures a value bound in its arm. Some closure
// of a declined type cannot be owned by counted data, but the one captured nearly always can, and its
// header says so: it is counted already, or its environment is owned when copied. Each such closure
// asks at run time and is made counted when every such capture can be owned, holding references to
// the matched parts and to the owners it captures, and as the arena closure with its arena copies
// otherwise. A counted one is kept in an owned slot of the match, released or handed over as a call's
// closure result is; a function returning it makes it counted only when its caller asked for the
// closure (GRC_NO_RUNTIMECOUNTEDARMCLOSURES).
//
// The closure a function's let chain returns over a counted closure of a declined type it bound
// (`let f = match .. in given (u) -> f(u) + "!"`) is made the same way: its arena form copied that
// closure with everything it holds.
public sealed partial class Lowering
{
    private static bool RunTimeCountedArmClosuresEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RUNTIMECOUNTEDARMCLOSURES") is null
            && EscapingClosureUnownedCaptureEnabled
            && TupleResultPartsEnabled
            && WholeResultHandOverEnabled;

    // Where the counted closures of a match are kept, and whether only an asking caller gets one.
    private sealed record RunTimeCountedArms(int OwnedSlot, int PredecessorSlot, bool OnlyWhenRequested, List<Expr> Results);

    private readonly Dictionary<Expr.Lambda, RunTimeCountedArms> _runTimeCountedArms = new(ReferenceEqualityComparer.Instance);

    // What the counted form of a closure owns: values without an owner here, retained or copied, the
    // captured closures asked about at run time, and owners of this function it takes a reference of.
    private sealed record RunTimeCountedCaptures(HashSet<string> Owned, List<string> Asked, HashSet<string> Retained);

    // The owners the counted closure being made takes a reference of, which stay with their scope.
    private HashSet<string>? _runTimeRetainedCaptures;

    // Registers the arms' closures; null when the match is no such match.
    private RunTimeCountedArms? RegisterRunTimeCountedArms(Expr.Match match, int valueTemp, bool tailPosition, LoweredValueRequest request)
    {
        NoteCapturelessClosuresOfMatchArms(match);
        if (!RunTimeCountedArmClosuresEnabled
            || _closureLabelFacts is null
            || !MayCountMatchArmClosures(match, valueTemp, tailPosition, request)
            || ArmsAreClosuresOverMatchedParts(match))
        {
            return null;
        }

        List<Expr> closures = [];
        bool capturesPart = false;
        foreach (MatchCase matchCase in match.Cases)
        {
            HashSet<string> parts = new(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, parts);
            CollectArmClosures(matchCase.Body, parts, closures, ref capturesPart, 0);
        }

        if (!capturesPart)
        {
            return null;
        }

        // Anywhere else the closure must die with the function: its result can hold none.
        bool returned = _tcoCtx is null && ReachesFunctionResult(_functionBodyExpr, match, 0);
        return returned || IsKnownClosureFreeType(_functionBodyResultType) || LoopReturnsNoClosure()
            ? OpenRunTimeCountedArms(closures, returned)
            : null;
    }

    private RunTimeCountedArms OpenRunTimeCountedArms(List<Expr> closures, bool onlyWhenRequested)
    {
        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        RunTimeCountedArms arms = new(ownedSlot, predecessorSlot, onlyWhenRequested, closures);
        foreach (Expr closure in closures)
        {
            if (closure is Expr.Lambda lambda)
            {
                _runTimeCountedArms[lambda] = arms;
            }
            else if (closure is Expr.Call call && RunTimeCountedArmCallsEnabled)
            {
                _runTimeCountedArmCalls[call] = arms;
            }
        }

        return arms;
    }

    // The closure literals an arm results in, and the calls over matched parts it does. `parts` holds
    // the names of the parts, a let naming or using one included.
    private void CollectArmClosures(Expr body, HashSet<string> parts, List<Expr> closures, ref bool capturesPart, int depth)
    {
        switch (body)
        {
            case Expr.If conditional when depth < 32:
                CollectArmClosures(conditional.Then, parts, closures, ref capturesPart, depth + 1);
                CollectArmClosures(conditional.Else, parts, closures, ref capturesPart, depth + 1);
                break;
            case Expr.Let let when depth < 32:
                HashSet<string> inner = new(parts, StringComparer.Ordinal);
                if (FreeVars(let.Value, new HashSet<string>(StringComparer.Ordinal)).Overlaps(parts))
                {
                    inner.Add(let.Name);
                }

                // `let k = given (u) -> .. in k`: the closure is the arm's result under a name.
                CollectArmClosures(
                    let is { Value: Expr.Lambda, Body: Expr.Var result } && string.Equals(result.Name, let.Name, StringComparison.Ordinal) ? let.Value : let.Body,
                    inner, closures, ref capturesPart, depth + 1);
                break;
            case Expr.Lambda lambda:
                closures.Add(lambda);
                capturesPart |= FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName }).Overlaps(parts);
                break;
            case Expr.Call call when FreeVars(call, new HashSet<string>(StringComparer.Ordinal)).Overlaps(parts):
                closures.Add(call);
                capturesPart = true;
                break;
        }
    }

    // Null when the closure captures something its counted form could not hold.
    private RunTimeCountedCaptures? ClassifyRunTimeCountedCaptures(Expr.Lambda lambda)
    {
        RunTimeCountedCaptures captures = new(new HashSet<string>(StringComparer.Ordinal), [], new HashSet<string>(StringComparer.Ordinal));
        foreach (string name in FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName }))
        {
            if (IsScalarOrKnownFunction(name))
            {
                continue;
            }

            OwnershipInfo? owner = LookupOwnedValue(name);
            if (owner is { RuntimeManaged: true })
            {
                if (owner is not { IsResource: false, IsResourceBearing: false, IsDropped: false, PerceusPatternOwner: false }
                    || owner.FrameDepth != _lambdaDepth
                    || SlotBindingOf(name) is not { } binding
                    || !(CanArenaReset(Prune(binding.Type)) || IsRetainableClosurePart(Prune(binding.Type))))
                {
                    return null;
                }

                captures.Retained.Add(name);
                continue;
            }

            if (owner is { IsResource: true } or { IsResourceBearing: true })
            {
                return null;
            }

            // An owner that is not counted is an arena value of this function, copied as an unowned one is.
            TypeRef type = Prune(Lookup(name)?.Type ?? new TypeRef.TInt());
            if (owner is null && !IsUnownedHeapCapture(name, out _))
            {
                continue;
            }

            if (!CanOwnEscapingCapture(type))
            {
                if (type is not TypeRef.TFun || ContainsUnresolvedLayoutType(type, []))
                {
                    return null;
                }

                captures.Asked.Add(name);
            }

            captures.Owned.Add(name);
        }

        return captures;
    }

    private bool IsKnownClosureFreeType(TypeRef? type)
        => type is not null
            && !ContainsUnresolvedLayoutType(Prune(type), [])
            && HoldsNoArenaClosure(type, new HashSet<string>(StringComparer.Ordinal));

    // A loop's result type is not known while its body is lowered, but its exits are: each a literal,
    // an arithmetic result, or a parameter of a closure-free type that nothing in the body rebinds.
    private bool LoopReturnsNoClosure()
    {
        if (_tcoCtx is not { Body: { } body } tco)
        {
            return false;
        }

        List<Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        return exits.Count > 0 && exits.TrueForAll(exit => exit switch
        {
            Expr.IntLit or Expr.StrLit or Expr.BoolLit or Expr.Add or Expr.Subtract or Expr.Multiply => true,
            Expr.Var variable => tco.ParamNames.IndexOf(variable.Name) is int ordinal and >= 0
                && tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type)
                && IsKnownClosureFreeType(type)
                && !RebindsName(body, variable.Name),
            _ => false,
        });
    }

    private static bool RebindsName(Expr expression, string name)
    {
        HashSet<string> binders = new(StringComparer.Ordinal);
        switch (expression)
        {
            case Expr.Let let:
                binders.Add(let.Name);
                break;
            case Expr.LetRecursive recursive:
                binders.Add(recursive.Name);
                break;
            case Expr.LetResult result:
                binders.Add(result.Name);
                break;
            case Expr.Lambda lambda:
                binders.Add(lambda.ParamName);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectPatternBinders(matchCase.Pattern, binders);
                }

                break;
        }

        return binders.Contains(name) || BinderScanChildren(expression).Any(child => RebindsName(child, name));
    }

    // Whether the function returns what the match evaluates to. The match being lowered may have lost
    // unreachable arms, so it is recognized by the value it matches.
    private static bool ReachesFunctionResult(Expr? from, Expr.Match target, int depth)
        => from is not null
            && depth <= 32
            && ((from is Expr.Match candidate && ReferenceEquals(candidate.Value, target.Value)) || from switch
            {
                Expr.Let let => ReachesFunctionResult(let.Body, target, depth + 1),
                Expr.LetRecursive recursive => ReachesFunctionResult(recursive.Body, target, depth + 1),
                Expr.If conditional => ReachesFunctionResult(conditional.Then, target, depth + 1) || ReachesFunctionResult(conditional.Else, target, depth + 1),
                Expr.Match match => match.Cases.Any(matchCase => ReachesFunctionResult(matchCase.Body, target, depth + 1)),
                _ => false,
            });

    private (int, TypeRef) LowerRunTimeCountedArm(Expr.Lambda lambda, RunTimeCountedArms arms, LoweredValueRequest request)
    {
        LoweredValueRequest arenaRequest = request with { RuntimeRepresentation = request.RuntimeRepresentation & ~LoweredValueRuntimeRepresentation.Closure };
        if (ClassifyRunTimeCountedCaptures(lambda) is not { } captures)
        {
            return LowerLambda(lambda, request: arenaRequest);
        }

        int resultSlot = NewLocal();
        string arenaLabel = NewLabel("arm_closure_arena");
        string doneLabel = NewLabel("arm_closure_done");
        int start = _inst.Count;
        foreach (string name in captures.Asked)
        {
            EmitJumpUnlessCountedDataMayOwn(LowerExpr(new Expr.Var(name)).Temp, arenaLabel);
        }

        (int countedTemp, TypeRef type) = LowerCountedForm(lambda, captures, request);
        if (arms.OnlyWhenRequested && !IsReturnedAlwaysCounted(type))
        {
            InsertEmitted(start, () => EmitJumpUnlessTuplePartsRequested(arenaLabel));
        }

        Emit(new IrInst.StoreLocal(resultSlot, countedTemp));
        Emit(new IrInst.StoreLocal(arms.OwnedSlot, countedTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        (int arenaTemp, TypeRef arenaType) = LowerLambda(lambda, request: arenaRequest);
        Unify(type, arenaType);
        Emit(new IrInst.StoreLocal(resultSlot, arenaTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return (resultTemp, type);
    }

    // A function's result of an admitted closure type is settled as a counted closure at its return,
    // whatever its caller asked.
    private bool IsReturnedAlwaysCounted(TypeRef type)
        => ResolveTypeDeep(type) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && IsClosureTypeAdmitted(function);

    // Emits before the instruction at the index, once what followed it is known.
    private void InsertEmitted(int index, Action emit)
    {
        int end = _inst.Count;
        emit();
        List<IrInst> emitted = _inst.GetRange(end, _inst.Count - end);
        _inst.RemoveRange(end, emitted.Count);
        _inst.InsertRange(index, emitted);
        ShiftRecordedInstructionIndices(index - 1, emitted.Count);
    }

    private (int, TypeRef) LowerCountedForm(Expr.Lambda lambda, RunTimeCountedCaptures captures, LoweredValueRequest request)
    {
        HashSet<string>? outerRetained = _runTimeRetainedCaptures;
        _runTimeRetainedCaptures = captures.Retained;
        _escapingClosureOwnedCaptures[lambda] = captures.Owned;
        try
        {
            return LowerLambda(lambda, request: request.AddRuntime(condition: true, LoweredValueRuntimeRepresentation.Closure));
        }
        finally
        {
            _ = _escapingClosureOwnedCaptures.Remove(lambda);
            _runTimeRetainedCaptures = outerRetained;
        }
    }

    // The closure a let chain returns over a counted closure of a declined type the chain bound.
    private bool IsReturnedOverDeclinedClosureOwner(Expr.Lambda lambda)
        => RunTimeCountedArmClosuresEnabled
            && GeneralRcEnabled
            && _closureLabelFacts is not null
            && _tcoCtx is null
            && _lambdaDepth > 0
            && AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && IsFunctionResultTerminal(lambda)
            && FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName }).Any(name =>
                LookupOwnedValue(name) is { RuntimeManaged: true, Type: { } type } owner
                && owner.FrameDepth == _lambdaDepth
                && Prune(type) is TypeRef.TFun function
                && !HasFreeTypeVariables(function)
                && !IsClosureTypeAdmitted(function));

    private (int, TypeRef) LowerReturnedOverDeclinedClosureOwner(Expr.Lambda lambda, LoweredValueRequest request)
    {
        RunTimeCountedArms arms = OpenRunTimeCountedArms([], onlyWhenRequested: true);
        return KeepRunTimeCountedArmResult(arms, LowerRunTimeCountedArm(lambda, arms, request));
    }

    // A counted closure is retained; an arena one is copied, soundly when its header says the copy
    // owns its environment.
    private void EmitJumpUnlessCountedDataMayOwn(int closureTemp, string label)
    {
        string ownableLabel = NewLabel("captured_closure_ownable");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, closureTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int arenaTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(arenaTemp, countedTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(arenaTemp, ownableLabel));
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, closureTemp, 16));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, ClosureEnvironmentOwnedWhenCopiedBit));
        int ownedTemp = NewTemp();
        Emit(new IrInst.AndInt(ownedTemp, packedTemp, bitTemp));
        int ownsTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(ownsTemp, ownedTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(ownsTemp, label));
        Emit(new IrInst.Label(ownableLabel));
    }

    // The counted closure an arm made is the function's own, kept in an owned slot as one a callee
    // handed over is (KeepHandedOverClosureResult).
    private (int, TypeRef) KeepRunTimeCountedArmResult(RunTimeCountedArms? arms, (int Temp, TypeRef Type) result)
    {
        if (arms is null)
        {
            return result;
        }

        foreach (Expr closure in arms.Results)
        {
            _ = closure is Expr.Lambda lambda ? _runTimeCountedArms.Remove(lambda) : _runTimeCountedArmCalls.Remove((Expr.Call)closure);
        }

        // Arms that are calls over the matched parts are registered before the match's type is
        // known (`| p :: _ -> measure(p)`, an Int): a match that turned out to yield no closure
        // stored none in the slot, and a slot of an inline type has no release to emit
        // (GRC_NO_CLOSUREFREEARMRESULT).
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSUREFREEARMRESULT") is null
            && Prune(result.Type) is not (TypeRef.TFun or TypeRef.TVar or TypeRef.TTypeParam))
        {
            return result;
        }

        HandedOverClosureResults().Temps.Add(result.Temp);
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(arms.OwnedSlot, Prune(result.Type));
        NoteHandedOverClosureResultSlot(owned);
        NoteLoopKeptClosureResult(owned, result.Temp);
        RegisterGeneralRcOwnedPredecessor(arms.PredecessorSlot, Prune(result.Type), owned.Binders, arms.OwnedSlot);
        return result;
    }
}
