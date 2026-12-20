using Ashes.Frontend;

namespace Ashes.Semantics;

// A fresh reference-counted argument of a call whose result escapes (into the function's result, a
// loop successor or an aggregate that outlives the call) and may keep the argument while holding a
// closure the closure data gate declined: such a result lives in the arena, so a closure in it that
// captured the argument would hold a counted reference nothing ever releases. The caller hands the
// function an arena deep copy instead, made in the call's own arena window where the result's arena
// values are made, and releases the counted original before the call; the closure then keeps the
// arena lifetime with everything it reads (GRC_NO_DECLINEDCLOSUREARGUMENTARENACOPY). A result used
// where the call stands keeps the hand-over, which releases the argument once that use is done.
//
// A closure of an admitted type is the same arena closure until counted data stores it, and only
// that store's copy holds references of its own: a result that escapes some other way (returned
// from a wrapper before a counted list stores it) leaves the argument with the same never-released
// owned slot. Such a call copies the argument too, unless the call's consumer itself asks for a
// counted representation (GRC_NO_ADMITTEDCLOSUREARGUMENTARENACOPY); the store's copy then reads the
// arena copy into counted memory.
public sealed partial class Lowering
{
    private static bool DeclinedClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCLOSUREARGUMENTARENACOPY") is null;

    private static bool AdmittedClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ADMITTEDCLOSUREARGUMENTARENACOPY") is null;

    // The request of the call whose arguments are being applied.
    private LoweredValueRequest? _appliedCallRequest;

    private LoweredValueRequest? EnterCallResultTransfers(LoweredValueRequest request)
    {
        LoweredValueRequest? outer = _appliedCallRequest;
        _appliedCallRequest = request;
        return outer;
    }

    // Leaving a general call: the refresh let it noted is spent, and the enclosing call's request returns.
    private void LeaveCallResultTransfers(LoweredValueRequest? outer)
    {
        _pendingRefreshLet = null;
        _appliedCallRequest = outer;
    }

    private int CopyArgumentKeptByDeclinedClosureResult(
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        TypeRef finalResultType)
    {
        if (!DeclinedClosureArgumentArenaCopyEnabled
            || !GeneralRcEnabled
            || _appliedCallRequest is not { TransfersRuntimeManagedChildren: true } callRequest
            || !IsFreshRuntimeArgument(argument, argumentTemp)
            || !ArenaDeepCopyCoversValue(Prune(argumentType))
            || Prune(finalResultType) is TypeRef.TFun
            || ResultCopyHoldsNoClosure(finalResultType, new HashSet<string>(StringComparer.Ordinal))
            || (CountedResultOwnsItsClosures(finalResultType, new HashSet<string>(StringComparer.Ordinal))
                && (!AdmittedClosureArgumentArenaCopyEnabled || callRequest.RuntimeRepresentation != LoweredValueRuntimeRepresentation.None)))
        {
            return argumentTemp;
        }

        int arenaCopyTemp = EmitDeepCopyBehindRelease(argumentTemp, Prune(argumentType));
        EmitRuntimeManagedChildDrop(argumentTemp, Prune(argumentType));
        return arenaCopyTemp;
    }

    // The result type left once every remaining argument of the call is applied.
    private static TypeRef FinalCallResultType(TypeRef.TFun applied, int remainingArguments)
    {
        TypeRef result = applied.Ret;
        for (int index = 0; index < remainingArguments && result is TypeRef.TFun next; index++)
        {
            result = next.Ret;
        }

        return result;
    }

    // A value whose arena deep copy shares nothing with the original: strings and bytes, lists the
    // copy-out primitives or a synthesized copier clone with every head, and tuples and
    // constructors of such parts. A closure, a big integer or a resource would stay shallow.
    private bool ArenaDeepCopyCoversValue(TypeRef type)
        => type switch
        {
            TypeRef.TStr or TypeRef.TBytes => true,
            TypeRef.TList list => ArenaDeepCopyCoversElement(Prune(list.Element)),
            TypeRef.TTuple tuple => tuple.Elements.All(element => ArenaDeepCopyCoversElement(Prune(element))),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && !ContainsFunctionOrBigInt(named, new HashSet<string>(StringComparer.Ordinal))
                && IsDeepCopyOutSafeType(named),
            _ => false,
        };

    private bool ArenaDeepCopyCoversElement(TypeRef element)
        => CanArenaReset(element)
            || element is TypeRef.TList inner && CanArenaReset(Prune(inner.Element))
            || ArenaDeepCopyCoversValue(element) && (element is TypeRef.TStr || IsDeepCopyOutSafeType(element));

    private bool ContainsFunctionOrBigInt(TypeRef type, HashSet<string> visiting)
        => Prune(type) switch
        {
            TypeRef.TFun or TypeRef.TBigInt or TypeRef.TVar or TypeRef.TTypeParam => true,
            TypeRef.TList list => ContainsFunctionOrBigInt(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => ContainsFunctionOrBigInt(element, visiting)),
            TypeRef.TNamedType named => BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                || visiting.Add(Pretty(named))
                    && named.Symbol.Constructors.Any(constructor => Enumerable.Range(0, constructor.Arity).Any(index =>
                        ContainsFunctionOrBigInt(InstantiateConstructorParameterType(constructor, index, named), visiting))),
            _ => false,
        };
}
