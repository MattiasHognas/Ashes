using Ashes.Frontend;

namespace Ashes.Semantics;

// The arena deep copy coverage and call result type shared by the rules that hand a callee an arena
// copy of a fresh counted argument.
public sealed partial class Lowering
{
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
