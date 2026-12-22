namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private readonly Dictionary<TypeSymbol, bool> _selfReachingTypeDeclarations =
        new(ReferenceEqualityComparer.Instance);

    // A variant loop parameter of a generic type is placed on the reference-counted heap like a
    // monomorphic one when its declaration never names itself again (Maybe, Result): such a type is
    // no collection an in-place specialization rebuilds in its own region, only a wrapper around its
    // type arguments, and a value the contract normalizes and drops whole. Left in the arena it holds
    // the counted values each iteration stores into it, as `Some(reaches)`, which nothing releases.
    private bool IsGeneralRcTcoGenericWrapperParameterType(TypeRef.TNamedType named) =>
        named.TypeArgs.Count > 0
        && Environment.GetEnvironmentVariable("GRC_NO_GENERICWRAPPERLOOPPARAM") is null
        && !IsNonRegularRecursiveType(named)
        && !TypeDeclarationReachesItself(named.Symbol)
        && IsGeneralRcValueType(named);

    private bool TypeDeclarationReachesItself(TypeSymbol symbol)
    {
        if (_selfReachingTypeDeclarations.TryGetValue(symbol, out bool cached))
        {
            return cached;
        }

        var visited = new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance);
        bool reaches = symbol.Constructors.Any(constructor =>
            constructor.ParameterTypes.Any(field => FieldTypeNamesSymbol(field, symbol, visited)));
        _selfReachingTypeDeclarations[symbol] = reaches;
        return reaches;
    }

    private bool FieldTypeNamesSymbol(TypeRef type, TypeSymbol target, HashSet<TypeSymbol> visited) => Prune(type) switch
    {
        TypeRef.TList list => FieldTypeNamesSymbol(list.Element, target, visited),
        TypeRef.TTuple tuple => tuple.Elements.Any(element => FieldTypeNamesSymbol(element, target, visited)),
        TypeRef.TFun function => FieldTypeNamesSymbol(function.Arg, target, visited)
            || FieldTypeNamesSymbol(function.Ret, target, visited),
        TypeRef.TNamedType named => named.Symbol.Equals(target)
            || named.TypeArgs.Any(argument => FieldTypeNamesSymbol(argument, target, visited))
            || (visited.Add(named.Symbol)
                && named.Symbol.Constructors.Any(constructor =>
                    constructor.ParameterTypes.Any(field => FieldTypeNamesSymbol(field, target, visited)))),
        _ => false,
    };
}
