using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena post that reads an operation's argument. Where the owned-posts lowering is given up (a
// post capturing a closure no copy can own, such as a function parameter of the function holding
// the handle), a post is an arena closure holding the arm's parameters by their bare words, and it
// runs at its handle's fold, after the performing function has released the arguments: a counted
// list bound by a `let` around the perform was read after its scope freed it. The arm takes a
// reference to each counted value the post reads that is no top-level value when it builds the
// post, and the post gives it back once its body has run. A result that may hold a part of the
// value is made independent of it first; where it cannot be, the reference stays with the result
// (GRC_NO_ARENAPOSTKEEPSARGUMENTS).
public sealed partial class Lowering
{
    // Per arena post closure, by its body, the values it holds a reference to and gives back after it.
    private readonly Dictionary<Expr, List<(string Name, TypeRef Type)>> _arenaPostKeptValues = new(ReferenceEqualityComparer.Instance);

    // A function that may run under a pending arena post has general reference counting off. Every
    // arena post holds references of its own to what it reads, so a perform site there releases a
    // fresh argument as one under general reference counting does.
    private bool PerformsUnderArenaPostsKeepingValues
        => RuleSwitches.ARENAPOSTKEEPSARGUMENTS
            && !_ownedPostsLowering
            && AllowsAsyncIndependentRcPlacement
            && !AllowsOrdinaryRcPlacement;

    // Runs in the arm, before the post closure is built.
    private void KeepValuesReadByArenaPost(CapabilityPostExpr post, bool builtReferenceCounted)
    {
        if (!RuleSwitches.ARENAPOSTKEEPSARGUMENTS
            || _handleOwnsPosts
            || builtReferenceCounted
            || _inCoroutineBody
            || post.PostLambda is not Expr.Lambda lambda)
        {
            return;
        }

        HashSet<string> free = FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName });
        List<(string Name, TypeRef Type)> kept = [];
        foreach (string name in free.Order(StringComparer.Ordinal))
        {
            if (Lookup(name) is not { } binding || binding is Binding.Self || IsTopLevelValueCapture(name, binding))
            {
                continue;
            }

            TypeRef type = Prune(binding.Type);
            if (type is not (TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt or TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TFun)
                || ContainsUnresolvedLayoutType(type, [])
                || IsResourceBearing(type))
            {
                continue;
            }

            (int argumentTemp, _) = LowerExpr(new Expr.Var(name));
            string doneLabel = NewLabel("arena_post_argument_kept");
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, argumentTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
            Emit(new IrInst.RcDup(NewTemp(), argumentTemp, RuntimeManaged: true));
            Emit(new IrInst.Label(doneLabel));
            kept.Add((name, type));
        }

        if (kept.Count > 0)
        {
            _arenaPostKeptValues[lambda.Body] = kept;
        }
    }

    // Runs in the post, once its body's value is made and its type is known. Answers the body's
    // value, which is an arena copy of it when a kept value was released behind one.
    private int ReleaseValuesKeptByArenaPost(Expr.Lambda lambda, int bodyTemp, TypeRef bodyType)
    {
        if (!_arenaPostKeptValues.TryGetValue(lambda.Body, out List<(string Name, TypeRef Type)>? kept))
        {
            return bodyTemp;
        }

        TypeRef resultType = Prune(bodyType);
        int resultTemp = bodyTemp;
        bool resultIndependent = false;
        foreach ((string name, TypeRef type) in kept)
        {
            if (!PerformResultHoldsNoHeapValue(resultType) && ResultTypeMayHoldPartOf(resultType, type))
            {
                if (!resultIndependent && !TryMakeArenaPostResultIndependent(ref resultTemp, resultType))
                {
                    continue;
                }

                resultIndependent = true;
            }

            (int argumentTemp, _) = LowerExpr(new Expr.Var(name));
            string doneLabel = NewLabel("arena_post_argument_released");
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, argumentTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
            EmitRuntimeManagedChildDrop(argumentTemp, type);
            Emit(new IrInst.Label(doneLabel));
        }

        return resultTemp;
    }
}
