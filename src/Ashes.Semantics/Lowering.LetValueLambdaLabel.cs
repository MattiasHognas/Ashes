using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A top-level <c>let</c> is given the label of the one lambda lowered inside its value, so calls
/// through the name resolve the function's compiled result ownership. That lambda is the value
/// itself only when the value is a lambda: in <c>let f = fold(0)(given (_) -> "none")</c>, and in
/// the same call applied at once (<c>fold(0)(given (_) -> "none")(0)</c>), the one lambda is an
/// argument, and the closure the call returns may be any other. Named for the argument, a closure
/// returning its captured string borrowed was called as one returning an owned string, and the
/// caller released the string the closure still held. Only a value that is the lambda, or whose
/// temp is the closure made of it, names the slot; any other call reads the closure's header at run
/// time (<c>GRC_NO_LETVALUELAMBDALABEL</c>).
/// </summary>
public sealed partial class Lowering
{
    private bool LetValueIsTheLambdaLoweredLast(Expr.Let let, int valueTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_LETVALUELAMBDALABEL") is not null
            || let.Value is Expr.Lambda
            || TryResolveKnownFunctionLabel(let.Value, out _)
            || DefinitionOf(valueTemp) switch
            {
                IrInst.MakeClosure closure => string.Equals(closure.FuncLabel, _lastLoweredLambdaLabel, StringComparison.Ordinal),
                IrInst.MakeClosureStack closure => string.Equals(closure.FuncLabel, _lastLoweredLambdaLabel, StringComparison.Ordinal),
                _ => false,
            };
}
