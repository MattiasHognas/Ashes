namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private readonly Dictionary<TypeSymbol, bool> _nonRegularTypeDeclarations =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// True when the named type's declaration is non-regular: expanding its constructors' field
    /// types from its own parameters re-enters a type constructor at a strictly larger
    /// instantiation, as in <c>type T(a) = | L(a) | N(T(List(a)))</c>. One value of such a type
    /// reaches unboundedly many distinct instantiations (<c>T(Int)</c>, <c>T(List(Int))</c>,
    /// <c>T(List(List(Int)))</c>, ...), so a type walk keyed by the printed instantiation never
    /// repeats a key and never ends. Every such walk refuses the type with its conservative answer:
    /// not admissible, not copyable, not complete, or "may hold".
    /// </summary>
    private bool IsNonRegularRecursiveType(TypeRef.TNamedType named) =>
        IsNonRegularTypeDeclaration(named.Symbol);

    /// <summary>
    /// True when a walk whose path set is <paramref name="path"/> re-enters the type constructor of a
    /// non-regular type it is already expanding (at another instantiation). An existential walk
    /// ("may this type hold X") answers such a re-entry from the type arguments alone: everything
    /// the deeper instantiation reaches beyond what its ancestor's fields reach is built from them.
    /// A walk that builds or proves something per instantiation refuses the type instead.
    /// </summary>
    private bool IsNonRegularReentry(TypeRef.TNamedType named, HashSet<string> path) =>
        IsNonRegularRecursiveType(named) && path.Contains(NonRegularPathKey(named.Symbol));

    /// <summary>Marks a non-regular type constructor as being expanded on the path; null for a regular one.</summary>
    private string? EnterNonRegularPath(TypeRef.TNamedType named, HashSet<string> path)
    {
        if (!IsNonRegularRecursiveType(named))
        {
            return null;
        }

        string key = NonRegularPathKey(named.Symbol);
        return path.Add(key) ? key : null;
    }

    private static void LeaveNonRegularPath(string? key, HashSet<string> path)
    {
        if (key is not null)
        {
            path.Remove(key);
        }
    }

    /// <summary>
    /// True when a value of the type can hold a value of a non-regular type: such a value lives in
    /// the arena, never on the counted heap, so a rule that hands its parts counted ownership (an
    /// element specialization storing a counted parameter into it) refuses it.
    /// </summary>
    private bool ReachesNonRegularType(TypeRef type) =>
        ReachesNonRegularType(type, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance));

    // Non-regularity belongs to the declaration, so each declaration is read once, generically; its
    // instantiation adds only what its type arguments hold.
    private bool ReachesNonRegularType(TypeRef type, HashSet<TypeSymbol> visited) => Prune(type) switch
    {
        TypeRef.TList list => ReachesNonRegularType(list.Element, visited),
        TypeRef.TTuple tuple => tuple.Elements.Any(element => ReachesNonRegularType(element, visited)),
        TypeRef.TFun function => ReachesNonRegularType(function.Arg, visited) || ReachesNonRegularType(function.Ret, visited),
        TypeRef.TNamedType named => IsNonRegularRecursiveType(named)
            || named.TypeArgs.Any(argument => ReachesNonRegularType(argument, visited))
            || (visited.Add(named.Symbol)
                && named.Symbol.Constructors.Any(constructor => constructor.ParameterTypes.Any(field => ReachesNonRegularType(field, visited)))),
        _ => false,
    };

    // A helper synthesized once per instantiation never ends on a non-regular type; every admission
    // that leads to one refuses such a type, so reaching one is a compiler fault, reported instead
    // of synthesizing without end.
    private void RequireRegularType(TypeRef.TNamedType named, string helper)
    {
        if (IsNonRegularRecursiveType(named))
        {
            throw new InvalidOperationException(
                $"Internal compiler error: a {helper} was requested for the non-regular type '{Pretty(named)}'.");
        }
    }

    // No printed type contains a NUL, so the marker never collides with a Pretty key.
    private static string NonRegularPathKey(TypeSymbol symbol) => "\0nonregular:" + symbol.Name;

    private bool IsNonRegularTypeDeclaration(TypeSymbol symbol)
    {
        if (_nonRegularTypeDeclarations.TryGetValue(symbol, out bool cached))
        {
            return cached;
        }

        TypeRef.TNamedType generic = new(
            symbol,
            symbol.TypeParameters.Select(parameter => (TypeRef)new TypeRef.TTypeParam(parameter)).ToList());
        bool nonRegular = ExpansionGrows(
            generic,
            new List<(TypeSymbol Symbol, int Size)>(),
            new HashSet<string>(StringComparer.Ordinal));
        _nonRegularTypeDeclarations[symbol] = nonRegular;
        return nonRegular;
    }

    // A walk whose every re-entry of a type constructor on the current path is at most as large as
    // the ancestor visits finitely many instantiations, so the shared visited set ends it; the first
    // strictly larger re-entry repeats forever and proves the declaration non-regular.
    private bool ExpansionGrows(TypeRef type, List<(TypeSymbol Symbol, int Size)> path, HashSet<string> visited)
    {
        switch (Prune(type))
        {
            case TypeRef.TList list:
                return ExpansionGrows(list.Element, path, visited);
            case TypeRef.TTuple tuple:
                return tuple.Elements.Any(element => ExpansionGrows(element, path, visited));
            case TypeRef.TFun function:
                return ExpansionGrows(function.Arg, path, visited) || ExpansionGrows(function.Ret, path, visited);
            case TypeRef.TPtr pointer:
                return ExpansionGrows(pointer.Pointee, path, visited);
            case TypeRef.TNamedType named:
                return NamedExpansionGrows(named, path, visited);
            default:
                return false;
        }
    }

    private bool NamedExpansionGrows(TypeRef.TNamedType named, List<(TypeSymbol Symbol, int Size)> path, HashSet<string> visited)
    {
        int size = TypeSize(named);
        foreach ((TypeSymbol symbol, int ancestorSize) in path)
        {
            if (ReferenceEquals(symbol, named.Symbol) && size > ancestorSize)
            {
                return true;
            }
        }

        if (named.Symbol.TypeParameters.Count != named.TypeArgs.Count
            || !visited.Add(Pretty(named)))
        {
            return named.TypeArgs.Any(argument => ExpansionGrows(argument, path, visited));
        }

        Dictionary<TypeParameterSymbol, TypeRef> typeParamMap = new();
        for (int index = 0; index < named.TypeArgs.Count; index++)
        {
            typeParamMap[named.Symbol.TypeParameters[index]] = named.TypeArgs[index];
        }

        path.Add((named.Symbol, size));
        bool grows = named.TypeArgs.Any(argument => ExpansionGrows(argument, path, visited))
            || named.Symbol.Constructors.Any(constructor => constructor.ParameterTypes.Any(
                fieldType => ExpansionGrows(ResolveFieldType(fieldType, typeParamMap), path, visited)));
        path.RemoveAt(path.Count - 1);
        return grows;
    }

    private int TypeSize(TypeRef type) => Prune(type) switch
    {
        TypeRef.TList list => 1 + TypeSize(list.Element),
        TypeRef.TTuple tuple => 1 + tuple.Elements.Sum(TypeSize),
        TypeRef.TFun function => 1 + TypeSize(function.Arg) + TypeSize(function.Ret),
        TypeRef.TPtr pointer => 1 + TypeSize(pointer.Pointee),
        TypeRef.TNamedType named => 1 + named.TypeArgs.Sum(TypeSize),
        _ => 1,
    };
}
