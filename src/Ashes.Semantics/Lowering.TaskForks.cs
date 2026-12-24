using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// Which task group a child belongs to that `fork` starts. The group is the one of the `async`
// activation around the fork. An async loop (a `let recursive` helper of an `async` body whose own body
// awaits) runs in a coroutine of its own, but it is a part of that body and no activation: it has no
// group, a child it forks is registered with the activation that waits for the loop, lives until that
// activation ends, and the child's error becomes the activation's result. The loop's own result is the
// bare value of its body, in which an error has no place.
public sealed partial class Lowering
{
    private static bool LoopForkScopeEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPFORKSCOPE") is null;

    /// <summary>
    /// The way the compiled form of an async loop is called: the number of arguments that make a call
    /// complete (0 for a name that is no async loop), and whether running it forks children into the
    /// activation that calls it.
    /// </summary>
    private readonly record struct CoroutineHelperShape(int Arity, bool ForksTasks);

    /// <summary>
    /// Whether evaluating an expression forks a child into the activation it is evaluated in: by a
    /// `fork` of its own, by one in an async loop it defines, or by naming an async loop that forks.
    /// The body of a nested `async` is an activation of its own, and a lambda's body is refused a fork.
    /// </summary>
    private bool ForksIntoActivation(Expr expression)
    {
        switch (expression)
        {
            case Expr.Var name when Lookup(name.Name) is { } binding:
                return binding is Binding.Intrinsic { Kind: IntrinsicKind.AsyncFork } || binding.CoroutineHelper.ForksTasks;
            case Expr.QualifiedVar member:
                return string.Equals(member.Name, "fork", StringComparison.Ordinal)
                    && string.Equals(ResolveModuleAlias(member.Module), "Ashes.Task", StringComparison.Ordinal);
            case Expr.Lambda:
                return false;
            case Expr.LetRecursive { Value: Expr.Lambda loop } definition:
                return ForksIntoActivation(GetInnermostBody(loop)) || ForksIntoActivation(definition.Body);
        }

        if (IsAsyncIntrinsicCall(expression))
        {
            return false;
        }

        bool forks = false;
        _ = MapChildExpressions(expression, child =>
        {
            forks = forks || ForksIntoActivation(child);
            return child;
        });
        return forks;
    }

    // The slots of the names the body of the innermost async loop took over from the activation around it,
    // its parameters left out; null outside the body of an async loop.
    private HashSet<int>? _asyncLoopCaptureSlots;

    // Notes the captured names of a loop whose body is lowered next; answers what the caller puts back.
    private HashSet<int>? EnterAsyncLoopCaptures(IEnumerable<string> captureNames, List<int> parameterSlots)
    {
        HashSet<int>? enclosing = _asyncLoopCaptureSlots;
        _asyncLoopCaptureSlots = [.. captureNames
            .Select(name => Lookup(name) is Binding.Local local ? local.Slot : -1)
            .Except(parameterSlots)];
        return enclosing;
    }

    /// <summary>
    /// Lowers the task a `fork` starts. The child lives until the activation ends. What an async loop
    /// holds of its own is released before that: a parameter with the round or with the loop, a name
    /// bound in the round with its scope. A reference-counted value of such a name is copied into the
    /// memory the child lies in, and the task is made from the copy. A value that lies in that memory
    /// already stays where it is, since a loop that forked gives none of it back.
    /// </summary>
    private (int, TypeRef) LowerForkedTask(Expr task)
    {
        if (_asyncLoopCaptureSlots is not { } captureSlots || !LoopForkScopeEnabled)
        {
            return LowerExpr(task).AsPair();
        }

        ImmutableSortedDictionary<string, Binding> scope = _scopes.Peek();
        ImmutableSortedDictionary<string, Binding> childScope = scope;
        foreach (string name in FreeVars(task, new HashSet<string>(StringComparer.Ordinal)).Order(StringComparer.Ordinal))
        {
            if (Lookup(name) is not Binding.Local { CoroutineHelperArity: 0 } local || captureSlots.Contains(local.Slot))
            {
                continue;
            }

            TypeRef type = Prune(local.Type);
            if (type is TypeRef.TVar || CanArenaReset(type) || !EmitDeepCopyIsComplete(type))
            {
                continue;
            }

            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, local.Slot));
            int slot = NewLocal();
            Emit(new IrInst.StoreLocal(slot, EmitArenaCopyOfReferenceCounted(valueTemp, type, releasesSource: false)));
            childScope = childScope.SetItem(name, new Binding.Local(slot, local.Type));
        }

        _scopes.Push(childScope);
        (int, TypeRef) lowered = LowerExpr(task).AsPair();
        _scopes.Pop();
        return lowered;
    }

    /// <summary>
    /// A call of an async loop in a lambda runs the loop to its end inside the call, outside the body the
    /// lambda is written in, so the loop's fork is refused there like one written in the lambda.
    /// </summary>
    private void RefuseForkingLoopInLambda(Expr.Var helper, CoroutineHelperShape shape)
    {
        if (shape.ForksTasks && !_inCoroutineBody)
        {
            ReportDiagnostic(
                GetSpan(helper),
                $"Ashes.Task.fork() must be used inside an async task, but '{helper.Name}', which forks, is called in a function inside it.");
        }
    }
}
