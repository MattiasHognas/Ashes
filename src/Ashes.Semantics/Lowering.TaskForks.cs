using Ashes.Frontend;

namespace Ashes.Semantics;

// Which task group a child belongs to that `fork` starts. The group is the one of the `async`
// activation around the fork. An async loop (a `let recursive` helper of an `async` body whose own body
// awaits) runs in a coroutine of its own, but it is a part of that body and no activation: it has no
// group, a child it forks is registered with the activation that waits for the loop, lives until that
// activation ends, and the child's error becomes the activation's result. The loop's own result is the
// bare value of its body, in which an error has no place.
//
// The child outlives the round and the loop that forked it, and any scope of the body that ends before
// the group. What it captured is made its own as for a task `spawn` detaches (Lowering.DetachedTask.cs);
// the backend asks the child's frame for it where it registers the child.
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
            case Expr.Var name when Lookup(name.Name) is { CoroutineHelper.ForksTasks: true }:
                return true;
            case Expr.Lambda:
                return false;
            case Expr.LetRecursive { Value: Expr.Lambda loop } definition:
                return ForksIntoActivation(GetInnermostBody(loop)) || ForksIntoActivation(definition.Body);
        }

        return !IsAsyncIntrinsicCall(expression)
            && (IsForkReference(expression) || AnyChild(expression, ForksIntoActivation));
    }

    private bool IsForkReference(Expr expression) => expression switch
    {
        Expr.Var name => Lookup(name.Name) is Binding.Intrinsic { Kind: IntrinsicKind.AsyncFork },
        Expr.QualifiedVar member => string.Equals(member.Name, "fork", StringComparison.Ordinal)
            && string.Equals(ResolveModuleAlias(member.Module), "Ashes.Task", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>Whether an expression names `fork` anywhere, asked once for the whole program.</summary>
    private bool NamesFork(Expr expression) => IsForkReference(expression) || AnyChild(expression, NamesFork);

    private static bool AnyChild(Expr expression, Func<Expr, bool> holds)
    {
        bool found = false;
        _ = MapChildExpressions(expression, child =>
        {
            found = found || holds(child);
            return child;
        });
        return found;
    }

    /// <summary>
    /// A forked task may be complete already (`fromResult(Error(text))`): its result lies in a cell that
    /// names values of the forking code, and is read when the group ends. It gets a copy.
    /// </summary>
    private void EmitOwnResultOfCompletedChild(int taskTemp, TypeRef errorType, TypeRef successType)
    {
        if (!DetachedCapturesEnabled || !TryGetStandardResultParts(out TypeSymbol resultSymbol, out _, out _))
        {
            return;
        }

        int stateTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(stateTemp, taskTemp, TaskStructLayout.StateIndex));
        int completedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(completedTemp, TaskStructLayout.StateCompleted));
        int isCompleteTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(isCompleteTemp, stateTemp, completedTemp));
        string otherLabel = NewLabel("forked_task_runs");
        Emit(new IrInst.JumpIfFalse(isCompleteTemp, otherLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(resultTemp, taskTemp, TaskStructLayout.ResultSlot));
        int copyTemp = EmitDeepCopy(resultTemp, new TypeRef.TNamedType(resultSymbol, [Prune(errorType), Prune(successType)]));
        Emit(new IrInst.StoreMemOffset(taskTemp, TaskStructLayout.ResultSlot, copyTemp));
        Emit(new IrInst.Label(otherLabel));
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
