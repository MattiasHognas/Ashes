using Ashes.Frontend;

namespace Ashes.Semantics;

// The in-place reuse specialization on reference-counted cells. Its body builds every fresh node
// as a counted cell (a nullary one as the shared immortal cell) and copies every value it keeps
// from outside the accumulator onto the counted heap, so nothing lands in the persistent region.
// A matched node becomes a token through a run-time test: a unique counted cell is rewritten in
// place, its children moving into the arm's binders; a shared one is released and its children
// retained, so the arm builds a counted copy; an arena node (an accumulator the caller built in
// its arena, unique by the call's qualification) is rewritten in place as before. A child the arm
// never uses is released with the node. A caller under general reference counting takes it only
// when it can hand the accumulator over owned (Lowering.OwnedSpecializationAccumulator.cs).
public sealed partial class Lowering
{
    private static bool CountedReuseSpecializationSwitchOn =>
        Environment.GetEnvironmentVariable("GRC_NO_COUNTEDREUSESPECIALIZATION") is null;

    private bool CountedReuseSpecializationEnabled =>
        _configuration.EnableCountedReuseSpecialization && CountedReuseSpecializationSwitchOn;

    private bool InCountedReuseSpecialization => CountedReuseSpecializationEnabled && InReuseSpecializationBody;

    // The matched type of the innermost match being lowered, for the children of its tokens.
    private TypeRef.TNamedType? _countedReuseScrutineeType;

    private T WithCountedReuseScrutinee<T>(TypeRef valueType, Func<T> lowerArms)
    {
        TypeRef.TNamedType? saved = _countedReuseScrutineeType;
        _countedReuseScrutineeType = Prune(valueType) as TypeRef.TNamedType;
        try
        {
            return lowerArms();
        }
        finally
        {
            _countedReuseScrutineeType = saved;
        }
    }

    /// <summary>
    /// Whether a call takes the ordinary path instead of the counted specialization: under general
    /// reference counting unless the accumulator is an owned loop parameter the call can consume (see
    /// Lowering.OwnedSpecializationAccumulator.cs), and when an arm could keep a child twice or only
    /// on some paths, which a moved child cannot express.
    /// </summary>
    private bool DeclinesCountedReuseSpecialization(Expr.Lambda lambda, string linearParam, Expr accumulator)
        => CountedReuseSpecializationEnabled
            && ((GeneralRcEnabled && !CanHandOwnedAccumulatorToSpecialization(accumulator))
                || !CountedReuseChildrenUsedLinearly(GetInnermostBody(lambda), linearParam));

    private bool CountedReuseChildrenUsedLinearly(Expr body, string linearParam)
    {
        foreach (Expr.Match match in EnumerateFlowNodes(body).OfType<Expr.Match>())
        {
            if (match.Value is not Expr.Var scrutinee
                || !string.Equals(scrutinee.Name, linearParam, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (MatchCase matchCase in match.Cases)
            {
                if (!CountedReuseArmUsesChildrenLinearly(matchCase))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool CountedReuseArmUsesChildrenLinearly(MatchCase matchCase)
    {
        if (matchCase.Pattern is not Pattern.Constructor pattern
            || !_constructorSymbols.TryGetValue(pattern.Name, out ConstructorSymbol? ctor))
        {
            return matchCase.Pattern is not Pattern.Cons;
        }

        for (int index = 0; index < pattern.Patterns.Count && index < ctor.ParameterTypes.Count; index++)
        {
            if (CanArenaReset(ctor.ParameterTypes[index]))
            {
                continue;
            }

            if (pattern.Patterns[index] is not (Pattern.Var or Pattern.Wildcard))
            {
                return false;
            }

            if (pattern.Patterns[index] is Pattern.Var binder)
            {
                (int min, int max) = CountUsesPerPath(matchCase.Body, binder.Name);
                if (max > 1 || (max == 1 && min == 0) || (matchCase.Guard is { } guard && CountUsesPerPath(guard, binder.Name).Max > 0))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The fewest and most times one path through the expression reads the name; a read inside a
    // lambda counts as two, since the closure may run any number of times.
    private static (int Min, int Max) CountUsesPerPath(object? node, string name)
    {
        switch (node)
        {
            case null or string:
                return (0, 0);
            case Expr.Var variable:
                return string.Equals(variable.Name, name, StringComparison.Ordinal) ? (1, 1) : (0, 0);
            case Expr.Lambda lambda:
                return CountUsesPerPath(lambda.Body, name).Max > 0 ? (2, 2) : (0, 0);
            case Expr.If conditional:
                {
                    (int cMin, int cMax) = CountUsesPerPath(conditional.Cond, name);
                    (int tMin, int tMax) = CountUsesPerPath(conditional.Then, name);
                    (int eMin, int eMax) = CountUsesPerPath(conditional.Else, name);
                    return (cMin + Math.Min(tMin, eMin), cMax + Math.Max(tMax, eMax));
                }

            case Expr.Match match:
                {
                    (int vMin, int vMax) = CountUsesPerPath(match.Value, name);
                    int armMin = int.MaxValue;
                    int armMax = 0;
                    foreach (MatchCase matchCase in match.Cases)
                    {
                        (int gMin, int gMax) = CountUsesPerPath(matchCase.Guard, name);
                        (int bMin, int bMax) = CountUsesPerPath(matchCase.Body, name);
                        armMin = Math.Min(armMin, gMin + bMin);
                        armMax = Math.Max(armMax, gMax + bMax);
                    }

                    return (vMin + (armMin == int.MaxValue ? 0 : armMin), vMax + armMax);
                }

            default:
                {
                    int min = 0;
                    int max = 0;
                    foreach (object? child in HandlerEffectChildren(node))
                    {
                        (int childMin, int childMax) = CountUsesPerPath(child, name);
                        min += childMin;
                        max += childMax;
                    }

                    return (min, max);
                }
        }
    }

    /// <summary>
    /// Turns the node an arm matched into a counted token: the node itself when it is an arena
    /// cell or a unique counted cell, 0 when it is shared (released, its used children retained) or
    /// immortal. A child the arm never uses is released when the node is taken.
    /// </summary>
    private int EmitCountedSpecializationToken(int valueTemp, Pattern pattern, Expr body, int fieldCount)
    {
        int tokenSlot = NewLocal();
        int referenceCountedTemp = NewTemp();
        // Asked of the region alone: another thread's counted node must not take the arena arm,
        // which reuses the node as it is; the counted arm gives no token for it.
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, valueTemp, AnyThread: true));
        string arenaLabel = NewLabel("counted_token_arena");
        string doneLabel = NewLabel("counted_token_done");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, arenaLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.DropReuse(countedTemp, valueTemp, fieldCount, RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(tokenSlot, countedTemp));
        EmitCountedTokenChildOwnership(countedTemp, valueTemp, pattern, body);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        Emit(new IrInst.StoreLocal(tokenSlot, valueTemp));
        Emit(new IrInst.Label(doneLabel));
        int tokenTemp = NewTemp();
        Emit(new IrInst.LoadLocal(tokenTemp, tokenSlot));
        return tokenTemp;
    }

    // A used child of a shared node is retained, since the arm keeps it while the node's other
    // owners keep theirs; an unused child of a taken node is released.
    private void EmitCountedTokenChildOwnership(int tokenTemp, int valueTemp, Pattern pattern, Expr body)
    {
        if (_countedReuseScrutineeType is not { } type
            || pattern is not Pattern.Constructor constructorPattern
            || !_constructorSymbols.TryGetValue(constructorPattern.Name, out ConstructorSymbol? ctor))
        {
            return;
        }

        bool tagless = IsTaglessConstructor(ctor);
        var unused = new HashSet<int>();
        foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(type, ctor))
        {
            Pattern childPattern = constructorPattern.Patterns[child.Index];
            bool used = childPattern is Pattern.Var binder && CountUsesPerPath(body, binder.Name).Max > 0;
            if (used)
            {
                int childTemp = NewTemp();
                Emit(new IrInst.GetAdtField(childTemp, valueTemp, child.Index, tagless));
                _ = EmitRuntimeReuseTransferredChild(childTemp, tokenTemp, RetainMayMeetEmptyList(child.Type));
            }
            else
            {
                unused.Add(child.Index);
            }
        }

        if (unused.Count > 0)
        {
            EmitRuntimeReuseTokenChildrenDrop(
                tokenTemp,
                new RuntimeReuseCleanup(type, ctor, new Dictionary<string, int>(StringComparer.Ordinal)),
                GetOwnedOrdinaryHeapChildren(type, ctor).Select(child => child.Index).Where(index => !unused.Contains(index)).ToHashSet());
        }
    }

    // The counted tokens a constructor took on some path.
    private readonly Dictionary<object, HashSet<int>> _consumedCountedTokenTemps = NewFunctionTempNotes();

    // Whether the cell a token is rewritten into is allocated by the run-time test: a runtime-managed
    // or counted token, which may be 0.
    private bool CountedTokenConsumed(ReuseToken token)
    {
        if (token.Counted)
        {
            NoteFunctionTemp(_consumedCountedTokenTemps, token.Temp);
        }

        return token.RuntimeManaged || token.Counted;
    }

    // A counted token the arm built nothing from on any path: its children belong to the arm's
    // binders, so only the cell itself is released, when it is a counted cell.
    private void ReleaseUnconsumedCountedToken(ReuseToken token)
    {
        if (IsNotedFunctionTemp(_consumedCountedTokenTemps, token.Temp))
        {
            return;
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int hasTokenTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasTokenTemp, token.Temp, zeroTemp));
        string doneLabel = NewLabel("counted_token_released");
        Emit(new IrInst.JumpIfFalse(hasTokenTemp, doneLabel));
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, token.Temp));
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, doneLabel));
        Emit(new IrInst.RcDrop(token.Temp, "counted_reuse_token", RuntimeManaged: true));
        Emit(new IrInst.Label(doneLabel));
    }

    // A child of the accumulator's own type is a node the specialization built or took over.
    private bool IsCountedSpecializationSelfType(TypeRef fieldType, TypeRef resultType)
        => fieldType is TypeRef.TNamedType field
            && Prune(resultType) is TypeRef.TNamedType result
            && ReferenceEquals(field.Symbol, result.Symbol);

    /// <summary>
    /// The owned counted reference a node keeps of a value from outside the accumulator: a retain
    /// of a counted value, a counted copy of an arena one.
    /// </summary>
    private int EmitCountedSpecializationFieldCopy(int fieldTemp, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (pruned is TypeRef.TNamedType or TypeRef.TList)
        {
            return EmitRuntimeManagedTcoDeepCopy(fieldTemp, pruned);
        }

        return EmitReferenceOrCopy(fieldTemp, () =>
        {
            int copiedTemp = NewTemp();
            Emit(new IrInst.CopyOutArena(
                copiedTemp,
                fieldTemp,
                TcoRuntimeManagedCopySize(pruned),
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
            return copiedTemp;
        });
    }
}
