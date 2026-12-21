using Ashes.Frontend;

namespace Ashes.Semantics;

// A let-bound argument with no counted owner of its own, built by a top-level function from scalar
// arguments only (`let cases = makeCases(n) in [renderer(cases)(env)]`, `let f = renderer(cases)(env)
// in ...`), of a call whose result is a closure the closure data gate declined. The arena closure
// may hold parts of the argument, so the walk for the owned slots the result reaches kept the slot
// holding the argument and it was never released. The copy rule for such an argument
// (IsMarkerReleasedLetArgument) was reached only when the call's own request transfers its children
// (a tuple element of the result); a list element of the result or a let value is not such a
// request. The argument is passed as its shares-nothing arena copy there too, and the original is
// released at the return (GRC_NO_SCALARBUILTLETARGUMENTARENACOPY).
//
// The copy costs no more than building the value did: the value is made by a call from scalars, so
// it shares nothing with a structure that grows around the call (an accumulator, a map threaded
// through a loop), and each such value is copied once, by the one call reading it.
public sealed partial class Lowering
{
    private static bool ScalarBuiltLetArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SCALARBUILTLETARGUMENTARENACOPY") is null;

    // The arena let owners whose value is a call of a top-level function on scalar arguments.
    private readonly HashSet<OwnershipInfo> _scalarBuiltLetOwners = new(ReferenceEqualityComparer.Instance);

    private void NoteScalarBuiltLetOwner(Expr.Let let, OwnershipInfo owner)
    {
        if (ScalarBuiltLetArgumentArenaCopyEnabled && IsScalarBuiltCall(let.Value))
        {
            _scalarBuiltLetOwners.Add(owner);
        }
    }

    private bool IsScalarBuiltCall(Expr value)
    {
        if (value is not Expr.Call)
        {
            return false;
        }

        List<Expr> arguments = [];
        return CollectCallArgs(value, arguments) is Expr.Var callee
            && TryResolveKnownFunctionLabel(callee, out string label)
            && _topLevelFunctionRefs.TryGetValue(callee.Name, out (string Label, TypeScheme Scheme) topLevel)
            && string.Equals(topLevel.Label, label, StringComparison.Ordinal)
            && arguments.Count > 0
            && arguments.TrueForAll(argument => IsScalarExpression(argument, 0));
    }

    private bool IsScalarExpression(Expr expression, int depth)
        => depth <= 64 && expression switch
        {
            Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.BoolLit or Expr.RuneLit => true,
            Expr.Var variable => Lookup(variable.Name) is Binding.Local or Binding.Env or Binding.Scheme or Binding.EnvScheme
                && IsScalarType(Prune(Lookup(variable.Name)!.Type)),
            Expr.Add or Expr.Subtract or Expr.Multiply or Expr.Divide or Expr.Modulo
                or Expr.BitwiseAnd or Expr.BitwiseOr or Expr.BitwiseXor or Expr.ShiftLeft or Expr.ShiftRight
                => EnumerateChildren(expression).All(child => IsScalarExpression(child, depth + 1)),
            _ => false,
        };

    private static bool IsScalarType(TypeRef type)
        => type is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune;

    // The call's result is the declined closure itself; the argument is copied whatever the call's
    // request, when it is such a let owner.
    private bool TryCopyScalarBuiltLetArgument(Expr argument, int argumentTemp, TypeRef argumentType, TypeRef finalResultType, out int copyTemp)
    {
        copyTemp = argumentTemp;
        TypeRef type = Prune(argumentType);
        if (!ScalarBuiltLetArgumentArenaCopyEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || argument is not Expr.Var letArgument
            || Prune(finalResultType) is not TypeRef.TFun resultFunction
            || IsClosureDataAdmissible(resultFunction)
            || !(IsMarkerReleasedLetArgument(letArgument.Name, type) || IsScalarBuiltLoopLetArgument(letArgument.Name, type))
            || LookupOwnedValue(letArgument.Name) is not { } owner
            || !_scalarBuiltLetOwners.Contains(owner)
            || !ArgumentArenaCopySharesNothing(type))
        {
            return false;
        }

        copyTemp = EmitMarkerReleasedLetArgumentCopy(argument, argumentTemp, type);
        NoteLoopArgumentCopied(argument);
        return true;
    }
}
