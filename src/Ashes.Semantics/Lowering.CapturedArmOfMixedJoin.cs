using Ashes.Frontend;

namespace Ashes.Semantics;

// An arm answering a value the function's environment holds (`let recursive inner j a = if j == 2 then
// a else inner(j + 1)(if j == 0 then q else a)`, `q` a counted tuple of the scope around it) takes a
// reference for the join. Beside an arm that owns nothing, in a type still open where the arms join (`q`
// holds an empty list whose element only the call of `inner` settles), the arms are not normalized and
// the join is no owned value: nobody released that reference, and the tuple with its parts was left
// behind each round.
//
// The arm answers the value borrowed, and each call takes a reference to the result, kept in an owned
// slot as any call's owned result is. The environment holds the value until the call returns, but
// the let the value belongs to may end before the result is done with (`let make i = let q = .. in let
// recursive inner .. in inner(0)(x)`). So every call must be seen: only a function each mention of
// which is a full call in the body of its own let, or a tail call of its own, answers this way. One
// handed on or partly applied keeps the reference its arm took (GRC_NO_CAPTUREDARMOFMIXEDJOIN).
public sealed partial class Lowering
{
    private static bool CapturedArmOfMixedJoinEnabled
        => RuleSwitches.CAPTUREDARMOFMIXEDJOIN;

    // The local function being lowered whose every call is seen, and whether an arm of it borrowed.
    private string? _everyCallSeenFunction;

    private bool _everyCallSeenFunctionBorrows;

    // The names of the functions with such an arm. A later function of the same name only takes and
    // releases a reference more.
    private readonly HashSet<string> _functionsAnsweringCapturedValues = new(StringComparer.Ordinal);

    private (int Temp, TypeRef Type) LowerSeeingEveryCall(Expr.LetRecursive let, Func<(int Temp, TypeRef Type)> lower)
    {
        (string? outerName, bool outerBorrows) = (_everyCallSeenFunction, _everyCallSeenFunctionBorrows);
        _everyCallSeenFunction = CapturedArmOfMixedJoinEnabled && GeneralRcEnabled && _lambdaDepth > 0 && !_inCoroutineBody && EveryMentionIsFullCall(let) ? let.Name : null;
        _everyCallSeenFunctionBorrows = false;
        try
        {
            (int Temp, TypeRef Type) value = lower();
            if (_everyCallSeenFunctionBorrows)
            {
                _functionsAnsweringCapturedValues.Add(let.Name);
            }

            return value;
        }
        finally
        {
            (_everyCallSeenFunction, _everyCallSeenFunctionBorrows) = (outerName, outerBorrows);
        }
    }

    private bool EveryMentionIsFullCall(Expr.LetRecursive let)
    {
        int arity = CountSourceLambdaParameters(let.Value);
        Expr body = let.Value;
        while (body is Expr.Lambda lambda)
        {
            if (string.Equals(lambda.ParamName, let.Name, StringComparison.Ordinal))
            {
                return false;
            }

            body = lambda.Body;
        }

        return arity > 0
            && CountNameOccurrences(body, let.Name) == FullTailCalls(body, let.Name, arity)
            && !EnumerateFlowNodes(let.Body).Any(node => node is null or Expr.Await or Expr.Perform or Expr.Handle || BindsName(node, let.Name))
            && CountNameOccurrences(let.Body, let.Name) == EnumerateFlowNodes(let.Body).Count(node => IsFullCallOf(node, let.Name, arity));
    }

    private static bool BindsName(Expr node, string name)
        => node switch
        {
            Expr.Let let => string.Equals(let.Name, name, StringComparison.Ordinal),
            Expr.LetResult let => string.Equals(let.Name, name, StringComparison.Ordinal),
            Expr.LetRecursive let => string.Equals(let.Name, name, StringComparison.Ordinal),
            Expr.Lambda lambda => string.Equals(lambda.ParamName, name, StringComparison.Ordinal),
            Expr.Match match => match.Cases.Any(matchCase => PatternBinds(matchCase.Pattern, name)),
            _ => false,
        };

    private static bool IsFullCallOf(Expr? node, string name, int arity)
    {
        int arguments = 0;
        while (node is Expr.Call call)
        {
            arguments++;
            node = call.Func;
        }

        return arguments == arity && node is Expr.Var callee && string.Equals(callee.Name, name, StringComparison.Ordinal);
    }

    private static int FullTailCalls(Expr expression, string name, int arity)
        => expression switch
        {
            Expr.If conditional => FullTailCalls(conditional.Then, name, arity) + FullTailCalls(conditional.Else, name, arity),
            Expr.Let let => FullTailCalls(let.Body, name, arity),
            Expr.LetRecursive let => FullTailCalls(let.Body, name, arity),
            Expr.Match match => match.Cases.Sum(matchCase => FullTailCalls(matchCase.Body, name, arity)),
            _ => IsFullCallOf(expression, name, arity) ? 1 : 0,
        };

    private void BorrowCapturedArmsOfMixedJoin(int resultTemp, IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        if (_everyCallSeenFunction is not { } function
            || _tcoCtx is not { } tco
            || !string.Equals(tco.SelfName, function, StringComparison.Ordinal)
            || _inCoroutineBody
            || IsRuntimeManagedResultTemp(resultTemp)
            || !ContainsUnresolvedLayoutType(Prune(resultType), []))
        {
            return;
        }

        List<JoinArm> reaching = [.. arms.Where(arm => !IsOwnershipNeutralArm(arm))];
        if (reaching.TrueForAll(IsReferenceCountedJoinArm) || LoopAnswerOwnsItsCapturedArms(tco, reaching, resultType))
        {
            return;
        }

        foreach (JoinArm arm in reaching)
        {
            if (arm.Store is { } store
                && DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true } retain
                && UseCountOfTemp(store.Source) == 1
                && IsReadOfEnvironment(retain.SourceTemp))
            {
                TurnOwnerDuplicateIntoBorrow(_inst.IndexOf(retain), retain);
                _everyCallSeenFunctionBorrows = true;
            }
        }
    }

    private bool IsReadOfEnvironment(int temp)
        => DefinitionOf(temp) switch
        {
            IrInst.LoadEnv => true,
            IrInst.Borrow borrow => DefinitionOf(borrow.SourceTemp) is IrInst.LoadEnv,
            _ => false,
        };

    // The caller's reference to what such a function answered, taken while the environment still holds
    // the value.
    private (int Temp, TypeRef Type) OwnAnswerOfCapturedValue(Expr root, (int Temp, TypeRef Type) result)
    {
        if (_functionsAnsweringCapturedValues.Count == 0
            || root is not Expr.Var callee
            || !_functionsAnsweringCapturedValues.Contains(callee.Name)
            || IsRuntimeManagedResultTemp(result.Temp)
            || Prune(result.Type) is not (TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TList or TypeRef.TVar))
        {
            return result;
        }

        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, result.Type);
        Emit(new IrInst.StoreLocal(ownedSlot, result.Temp));
        string arenaLabel = NewLabel("captured_answer_in_arena");
        EmitSkipUnlessReferenceCounted(result.Temp, arenaLabel);
        Emit(new IrInst.RcDup(NewTemp(), result.Temp, RuntimeManaged: true));
        Emit(new IrInst.Label(arenaLabel));
        return (TakeGeneralRcCallResultSlot(ownedSlot, predecessorSlot, result.Type), result.Type);
    }
}
