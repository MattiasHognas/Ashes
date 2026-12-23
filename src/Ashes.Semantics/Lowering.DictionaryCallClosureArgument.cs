namespace Ashes.Semantics;

// A counted closure passed to a constrained function whose closure result may keep it (`choose(f)(g)`
// returning one of its arguments or `given (k) -> f(k) + g(k)`) is retained for the result. The
// caller copies that result onto the counted heap at once, and the copy holds references of its own
// when the closure type is admitted to counted data, so the retain is the caller's to release, as an
// argument's of any other type is. It had no owner, and an argument the result keeps only inside
// another closure was retained by lifetime placement, which has none either
// (GRC_NO_DICTIONARYCALLCLOSUREARGUMENT).
public sealed partial class Lowering
{
    private bool OwnsDictionaryCallClosureArgument(TypeRef argumentType)
        => GeneralRcEnabled
            && !_inCoroutineBody
            && Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYCALLCLOSUREARGUMENT") is null
            && Prune(argumentType) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && IsClosureDataAdmissible(function);

    // Whether the retain of an argument goes to an owned slot: a closure only behind a closure
    // result, which is copied, or a result of a type that holds no closure (the chosen closure
    // applied at once, `choose(f)(g)(n)(1)`).
    private bool KeepsDictionaryCallArgumentInOwnedSlot(TypeRef argumentType, TypeRef resultType)
        => argumentType is TypeRef.TFun
            ? (Prune(resultType) is TypeRef.TFun || IsKnownClosureFreeType(resultType)) && OwnsDictionaryCallClosureArgument(argumentType)
            : !CanArenaReset(argumentType) && !ContainsUnresolvedLayoutType(argumentType, []);
}
