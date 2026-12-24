using Ashes.Frontend;

namespace Ashes.Semantics;

// `match w with | s :: _ -> Ashes.Byte.fromText(s)`: the Bytes value is the text itself, the same
// cell read under another type. Whoever hands the text on takes a reference to it, decided from the
// expression being a name; the call was no name, so an arm, a branch, a cell or a loop's next round
// received the text without a reference and the list it was matched out of released it. The
// readers that ask which variable a value is therefore look through the call
// (GRC_NO_TEXTREADASBYTES).
public sealed partial class Lowering
{
    private static bool TextReadAsBytesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TEXTREADASBYTES") is null;

    // The variable whose cell a call of Ashes.Byte.fromText yields; any other expression as it is.
    private Expr ThroughTextReadAsBytes(Expr expression)
        => expression is Expr.Call { Arg: Expr.Var variable } call
            && TextReadAsBytesEnabled
            && GeneralRcEnabled
            && IsBytesFromText(call.Func)
                ? variable
                : expression;

    private bool IsBytesFromText(Expr function)
        => function switch
        {
            Expr.QualifiedVar qualified => Lookup(qualified.Module) is null
                && BuiltinRegistry.TryGetModule(ResolveModuleAlias(qualified.Module), out var module)
                && module.Members.TryGetValue(qualified.Name, out var member)
                && member.Kind == BuiltinRegistry.BuiltinValueKind.BytesFromText,
            Expr.Var variable => Lookup(variable.Name) is Binding.Intrinsic { Kind: IntrinsicKind.BytesFromText },
            _ => false,
        };
}
