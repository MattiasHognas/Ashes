using Ashes.Frontend;

namespace Ashes.Semantics;

// Two shapes of a function building a chain of counted closures, one link per step, each link
// holding a reference of its own to the one before it.
public sealed partial class Lowering
{
    // `wrapped(i) = if i <= 0 then wrap(mk(1)) else wrap(wrapped(i - 1))`: the self call reaches a body
    // still being lowered, so its result was not known to be counted, and the reference it handed over
    // was released by nobody, one link per level. Where every exit of the function is a full call of a
    // function already compiled to return a counted value (or the self call itself), the result is
    // one too, and the caller owns it (GRC_NO_SELFCALLCOUNTEDCLOSURERESULT).
    private bool SelfCallReturnsCountedClosure(Expr rootExpr, int argumentCount, TypeRef callResultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SELFCALLCOUNTEDCLOSURERESULT") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !AllowsAsyncIndependentRcPlacement
            || !AllowsOrdinaryRcPlacement
            || Prune(callResultType) is not TypeRef.TFun function
            || ContainsUnresolvedLayoutType(function, [])
            || rootExpr is not Expr.Var callee
            || Lookup(callee.Name) is not Binding.Self
            || TopLevelFunctionLambda(callee.Name) is not { } lambda
            || CollectLambdaParams(lambda).Count != argumentCount)
        {
            return false;
        }

        Expr body = GetInnermostBody(lambda);
        List<Expr?> nodes = [.. EnumerateFlowNodes(body)];
        List<Expr> exits = [];
        CollectLoopExitLeaves(body, callee.Name, exits, 0);
        if (exits.Count == 0 || nodes.Contains(null))
        {
            return false;
        }

        HashSet<string> binders = BodyBinderNames(nodes);
        binders.UnionWith(CollectLambdaParams(lambda));
        return !binders.Contains(callee.Name) && exits.TrueForAll(exit => IsCallOfCountedResultFunction(exit, binders));
    }

    private bool IsCallOfCountedResultFunction(Expr exit, HashSet<string> binders)
    {
        int arguments = 0;
        Expr root = exit;
        while (root is Expr.Call call)
        {
            arguments++;
            root = call.Func;
        }

        return arguments > 0
            && root is Expr.Var callee
            && !binders.Contains(callee.Name)
            && CompiledResultRuntimeManaged(callee, arguments);
    }

    // `match some(wrap(f)) with | Some(h) -> chained(i - 1)(h)`: the link handed to a call whose arena
    // result keeps it waits in an owned slot the next iteration stores again, and the link before it
    // was overwritten unreleased. The earlier value is a predecessor as a closure parked for a curry
    // stage has one, released at the back edge behind the same run-time guards
    // (GRC_NO_HANDEDOVERCLOSUREPREDECESSOR).
    // A value of any other type is overwritten the same way where the loop's state stays in the arena
    // (`let a = part(x) in loop(i + 1)(n)(if c then a else st)(given (j) -> show(st))`, `part` answering
    // an arena list over a part of `x`). Its earlier value is a predecessor as an argument parked behind
    // a stage's result is: followed from the call's result, released at the back edge where no successor
    // reaches it, and otherwise kept on the list the loop releases at its return
    // (GRC_NO_HANDEDOVERARGUMENTPREDECESSOR).
    private int HandedOverArgumentPredecessorSlot(int ownedSlot, TypeRef valueType)
        => Environment.GetEnvironmentVariable(valueType is TypeRef.TFun ? "GRC_NO_HANDEDOVERCLOSUREPREDECESSOR" : "GRC_NO_HANDEDOVERARGUMENTPREDECESSOR") is null
            ? ParkedClosurePredecessorSlot(ownedSlot, valueType)
            : -1;

    private void RegisterHandedOverArgumentPredecessor(int predecessorSlot, TypeRef valueType, GeneralRcOwnedSlot owned)
    {
        if (predecessorSlot >= 0)
        {
            RegisterGeneralRcOwnedPredecessor(predecessorSlot, valueType, owned.Binders, owned.Slot);
            NoteParkedClosurePredecessor(predecessorSlot);
            if (valueType is not TypeRef.TFun)
            {
                NoteParkedStageArgumentPredecessor(predecessorSlot, _finishingCallResultTemp);
            }
        }
    }
}
