using Ashes.Frontend;

namespace Ashes.Semantics;

// A let's value passed to a constrained generic function that keeps it in the closure it returns
// (`let twiceOf f x = given (_u) -> f(x) + f(x)` with `let xs = .. in (n, twiceOf(join(""))(xs))`).
// Such a call applies the function's dictionaries first and its arguments after them
// (ApplyTraitDictionaryCallChain), and passed the value as it was: the closure read it, the let
// released it at the end of its scope, and the returned closure read freed cells. The function takes
// a reference of its own, kept behind the call's result as for any other call
// (Lowering.ReferenceBehindClosureCall.cs) (GRC_NO_EVIDENCECALLARGUMENTREFERENCE).
public sealed partial class Lowering
{
    private static bool EvidenceCallArgumentReferenceEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCECALLARGUMENTREFERENCE") is null;

    private void TakeReferencesBehindEvidenceCall(IReadOnlyList<Expr> arguments, List<int> argumentTemps, TypeRef functionType, TypeRef resultType)
    {
        if (!EvidenceCallArgumentReferenceEnabled
            || _inCoroutineBody
            || HoldsNoArenaClosure(resultType, new HashSet<string>(StringComparer.Ordinal)))
        {
            return;
        }

        TypeRef applied = Prune(functionType);
        for (int index = 0; index < arguments.Count && index < argumentTemps.Count && applied is TypeRef.TFun function; index++)
        {
            applied = Prune(function.Ret);
            if (arguments[index] is Expr.Var variable
                && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false })
            {
                _ = TryTakeReferenceBehindClosureCall(arguments[index], argumentTemps[index], Prune(function.Arg));
            }
        }
    }

    private void KeepReferencesBehindEvidenceCall(IReadOnlyList<Expr> arguments, int resultTemp)
    {
        NoteResultOfReferencesBehindCall(arguments, resultTemp);
        KeepReferencesBehindFinishedCall();
    }
}
