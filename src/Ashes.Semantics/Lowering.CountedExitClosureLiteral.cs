using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop exit that is a closure literal over the loop's own parameters (`then given (k) -> acc + f(k)`)
    // kept a closure position it captures in the arena: the exit releases the counted slot, and an
    // arena literal holds the slot's closure bare. The literal is made reference-counted instead and
    // takes a reference of its own to every counted parameter it captures (a closure the caller
    // handed the loop is copied, as a successor literal's capture is), so the exit's release of the
    // slot leaves the literal's reference, and its dropper releases it with the loop's result
    // (GRC_NO_COUNTEDEXITCLOSURELITERAL keeps such a position in the arena).
    private static bool CountedExitClosureLiteralEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDEXITCLOSURELITERAL") is null;

    // Whether an exit of the loop keeps the parameter in something other than such a literal.
    private bool ExitKeepsParameterBesideCountedLiteral(TcoContext tco, int ordinal)
    {
        if (!CountedExitClosureLiteralEnabled)
        {
            return AnyExitKeepsParameter(tco, ordinal);
        }

        if (tco.Body is not { } body || ordinal >= tco.ParamNames.Count)
        {
            return true;
        }

        List<Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        string name = tco.ParamNames[ordinal];
        return exits.Any(exit => exit is not Expr.Var
            && !IsCountedExitClosureLiteral(tco, exit)
            && ExpressionKeepsName(exit, name, 0));
    }

    // A closure literal every capture of which is a parameter of the loop the literal can own: a
    // value the arena can reset, a string, or a closure whose function type is admitted to
    // reference-counted data.
    private bool IsCountedExitClosureLiteral(TcoContext tco, Expr exit)
    {
        if (!CountedExitClosureLiteralEnabled || !GeneralRcEnabled || exit is not Expr.Lambda lambda)
        {
            return false;
        }

        HashSet<string> free = FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName });
        return free.Count > 0 && free.All(name => IsOwnableExitCapture(tco, name));
    }

    private bool IsOwnableExitCapture(TcoContext tco, string name)
    {
        int ordinal = tco.ParamNames.IndexOf(name);
        if (ordinal < 0 || !tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type))
        {
            return false;
        }

        return Prune(type) switch
        {
            TypeRef.TFun function => !ContainsUnresolvedLayoutType(function, []) && IsClosureDataAdmissible(function),
            TypeRef.TStr => true,
            TypeRef.TVar or TypeRef.TTypeParam => false,
            TypeRef pruned => CanArenaReset(pruned),
        };
    }

    // Lowers an exit literal of the loop being lowered whose captured closure position is counted
    // as a reference-counted closure holding references of its own.
    private (int, TypeRef) LowerLambdaOrCountedExitLiteral(Expr.Lambda lambda, LoweredValueRequest request)
    {
        CheckCapturesOfKeptLiteral(lambda);
        if (_runTimeCountedArms.TryGetValue(lambda, out RunTimeCountedArms? arms))
        {
            return LowerRunTimeCountedArm(lambda, arms, request);
        }

        if (IsReturnedOverDeclinedClosureOwner(lambda))
        {
            return LowerReturnedOverDeclinedClosureOwner(lambda, request);
        }

        if (_tcoCtx is not { } tco
            || !CapturesOnlyParameterSlots(tco, lambda)
            || !CapturesCountedClosureSlot(tco, lambda)
            || !IsLoopExitLeaf(tco, lambda)
            || !IsCountedExitClosureLiteral(tco, lambda))
        {
            return LowerRetainingArmClosure(lambda, request);
        }

        TcoContext? saved = _countedSuccessorClosureLoop;
        _countedSuccessorClosureLoop = tco;
        try
        {
            return LowerLambda(lambda, request: request.AddRuntime(condition: true, LoweredValueRuntimeRepresentation.Closure));
        }
        finally
        {
            _countedSuccessorClosureLoop = saved;
        }
    }

    // Every capture still names the loop's parameter (no `let` or pattern on the way to the exit
    // rebinds it).
    private bool CapturesOnlyParameterSlots(TcoContext tco, Expr.Lambda lambda)
        => FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName })
            .All(name => tco.ParamNames.IndexOf(name) is int ordinal and >= 0
                && ordinal < tco.ParamSlots.Count
                && Lookup(name) is Binding.Local { Slot: int slot }
                && slot == tco.ParamSlots[ordinal]
                && LookupOwnedValue(name) is null);

    private bool CapturesCountedClosureSlot(TcoContext tco, Expr.Lambda lambda)
    {
        HashSet<string> free = FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName });
        for (int ordinal = 0; ordinal < tco.ParamNames.Count && ordinal < tco.ParamSlots.Count; ordinal++)
        {
            if (free.Contains(tco.ParamNames[ordinal]) && tco.IsRuntimeManagedClosureSlot(tco.ParamSlots[ordinal]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLoopExitLeaf(TcoContext tco, Expr expression)
    {
        if (tco.Body is not { } body)
        {
            return false;
        }

        List<Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        return exits.Any(exit => ReferenceEquals(exit, expression));
    }
}
