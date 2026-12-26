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
        RememberedTypeAnswer(TypeQuestion.ReachesNonRegularType, type, static (lowering, asked) =>
            lowering.ReachesNonRegularType(asked, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance)));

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

    // A helper synthesized once per instantiation never ends on a non-regular type: each of its
    // constructors' fields mentions a strictly larger instantiation, so a new helper would be asked
    // for at every level. With the declared-helper rule on, one helper is keyed by the declaration
    // instead and serves every instantiation through its runtime tag dispatch; with the rule off,
    // such a type is refused, reported rather than synthesized without end.
    private void RequireRegularType(TypeRef.TNamedType named, string helper)
    {
        if (!RuleSwitches.NONREGULARDECLAREDHELPERS && IsNonRegularRecursiveType(named))
        {
            throw new InvalidOperationException(
                $"Internal compiler error: a {helper} was requested for the non-regular type '{Pretty(named)}'.");
        }
    }

    /// <summary>
    /// The cache key under which a reference-counted helper of the type is synthesized and
    /// remembered. A non-regular declaration keys one helper per declaration — its growing
    /// instantiations route back to that single function instead of asking for a new one at every
    /// level — while any other type keys its printed instantiation.
    /// </summary>
    private string RuntimeManagedHelperKey(TypeRef.TNamedType named) =>
        RuleSwitches.NONREGULARDECLAREDHELPERS && IsNonRegularRecursiveType(named)
            ? "nonregular:" + named.Symbol.Name
            : Pretty(named);

    // No printed type contains a NUL, so the marker never collides with a Pretty key.
    private static string NonRegularPathKey(TypeSymbol symbol) => "\0nonregular:" + symbol.Name;

    private bool IsNonRegularTypeDeclaration(TypeSymbol symbol)
    {
        if (_nonRegularTypeDeclarations.TryGetValue(symbol, out bool cached))
        {
            return cached;
        }

        bool nonRegular = HasGrowingParameterCycle(ParameterFlows(DeclarationsReachedFrom(symbol)));
        _nonRegularTypeDeclarations[symbol] = nonRegular;
        return nonRegular;
    }

    // Every declaration the given one mentions in a field type, directly or through another
    // declaration, itself included: the type constructors one of its values can hold.
    private List<TypeSymbol> DeclarationsReachedFrom(TypeSymbol symbol)
    {
        List<TypeSymbol> reached = new() { symbol };
        HashSet<TypeSymbol> seen = new(ReferenceEqualityComparer.Instance) { symbol };
        for (int index = 0; index < reached.Count; index++)
        {
            foreach (ConstructorSymbol constructor in reached[index].Constructors)
            {
                foreach (TypeRef field in constructor.ParameterTypes)
                {
                    CollectMentionedDeclarations(field, seen, reached);
                }
            }
        }

        return reached;
    }

    private void CollectMentionedDeclarations(TypeRef type, HashSet<TypeSymbol> seen, List<TypeSymbol> reached)
    {
        switch (Prune(type))
        {
            case TypeRef.TList list:
                CollectMentionedDeclarations(list.Element, seen, reached);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    CollectMentionedDeclarations(element, seen, reached);
                }

                break;
            case TypeRef.TFun function:
                CollectMentionedDeclarations(function.Arg, seen, reached);
                CollectMentionedDeclarations(function.Ret, seen, reached);
                break;
            case TypeRef.TPtr pointer:
                CollectMentionedDeclarations(pointer.Pointee, seen, reached);
                break;
            case TypeRef.TNamedType named:
                if (seen.Add(named.Symbol))
                {
                    reached.Add(named.Symbol);
                }

                foreach (TypeRef argument in named.TypeArgs)
                {
                    CollectMentionedDeclarations(argument, seen, reached);
                }

                break;
        }
    }

    // How type parameters flow between the declarations: a node is one type parameter of one
    // declaration, and a flow leads from a declaration's parameter to the parameter of each type
    // constructor it is passed to in a field type. The flow grows when the parameter is passed
    // wrapped (`T(List(a))`, `T(Maybe(a))`, `T((a, Int))`) rather than as itself (`T(a)`). Type
    // arguments that mention no parameter of the declaring type add no flow: a constant
    // instantiation such as `Maybe((Int, Int))` is one fixed type however large it is.
    private List<(int From, int To, bool Grows)> ParameterFlows(List<TypeSymbol> declarations)
    {
        Dictionary<TypeSymbol, int> firstNode = new(ReferenceEqualityComparer.Instance);
        int nodeCount = 0;
        foreach (TypeSymbol declaration in declarations)
        {
            firstNode[declaration] = nodeCount;
            nodeCount += declaration.TypeParameters.Count;
        }

        List<(int From, int To, bool Grows)> flows = new();
        foreach (TypeSymbol declaration in declarations)
        {
            if (declaration.TypeParameters.Count == 0)
            {
                continue;
            }

            foreach (ConstructorSymbol constructor in declaration.Constructors)
            {
                foreach (TypeRef field in constructor.ParameterTypes)
                {
                    CollectParameterFlows(declaration, field, firstNode, flows);
                }
            }
        }

        return flows;
    }

    private void CollectParameterFlows(
        TypeSymbol declaration,
        TypeRef type,
        Dictionary<TypeSymbol, int> firstNode,
        List<(int From, int To, bool Grows)> flows)
    {
        switch (Prune(type))
        {
            case TypeRef.TList list:
                CollectParameterFlows(declaration, list.Element, firstNode, flows);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    CollectParameterFlows(declaration, element, firstNode, flows);
                }

                break;
            case TypeRef.TFun function:
                CollectParameterFlows(declaration, function.Arg, firstNode, flows);
                CollectParameterFlows(declaration, function.Ret, firstNode, flows);
                break;
            case TypeRef.TPtr pointer:
                CollectParameterFlows(declaration, pointer.Pointee, firstNode, flows);
                break;
            case TypeRef.TNamedType named:
                CollectApplicationFlows(declaration, named, firstNode, flows);
                break;
        }
    }

    private void CollectApplicationFlows(
        TypeSymbol declaration,
        TypeRef.TNamedType application,
        Dictionary<TypeSymbol, int> firstNode,
        List<(int From, int To, bool Grows)> flows)
    {
        bool known = firstNode.TryGetValue(application.Symbol, out int targetFirst);
        int sourceFirst = firstNode[declaration];
        for (int position = 0; position < application.TypeArgs.Count; position++)
        {
            TypeRef argument = Prune(application.TypeArgs[position]);
            if (known && position < application.Symbol.TypeParameters.Count)
            {
                bool wrapped = argument is not TypeRef.TTypeParam;
                List<int> mentioned = new();
                CollectMentionedParameters(declaration, argument, mentioned);
                foreach (int parameter in mentioned)
                {
                    flows.Add((sourceFirst + parameter, targetFirst + position, wrapped));
                }
            }

            CollectParameterFlows(declaration, argument, firstNode, flows);
        }
    }

    private void CollectMentionedParameters(TypeSymbol declaration, TypeRef type, List<int> mentioned)
    {
        switch (Prune(type))
        {
            case TypeRef.TTypeParam parameter:
                for (int index = 0; index < declaration.TypeParameters.Count; index++)
                {
                    if (declaration.TypeParameters[index].Equals(parameter.Symbol) && !mentioned.Contains(index))
                    {
                        mentioned.Add(index);
                    }
                }

                break;
            case TypeRef.TList list:
                CollectMentionedParameters(declaration, list.Element, mentioned);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    CollectMentionedParameters(declaration, element, mentioned);
                }

                break;
            case TypeRef.TFun function:
                CollectMentionedParameters(declaration, function.Arg, mentioned);
                CollectMentionedParameters(declaration, function.Ret, mentioned);
                break;
            case TypeRef.TPtr pointer:
                CollectMentionedParameters(declaration, pointer.Pointee, mentioned);
                break;
            case TypeRef.TNamedType named:
                foreach (TypeRef argument in named.TypeArgs)
                {
                    CollectMentionedParameters(declaration, argument, mentioned);
                }

                break;
        }
    }

    // A cycle of flows returns a parameter to itself. Around a cycle with no growing flow it
    // returns unchanged, so the declarations on it are met at the instantiations already seen;
    // around a cycle with a growing flow it returns strictly larger every time, which is exactly
    // the unbounded family of instantiations.
    private static bool HasGrowingParameterCycle(List<(int From, int To, bool Grows)> flows)
    {
        Dictionary<int, List<int>> successors = new();
        foreach ((int from, int to, bool _) in flows)
        {
            if (!successors.TryGetValue(from, out List<int>? targets))
            {
                targets = new List<int>();
                successors[from] = targets;
            }

            targets.Add(to);
        }

        foreach ((int from, int to, bool grows) in flows)
        {
            if (grows && FlowReaches(to, from, successors))
            {
                return true;
            }
        }

        return false;
    }

    private static bool FlowReaches(int start, int goal, Dictionary<int, List<int>> successors)
    {
        HashSet<int> seen = new() { start };
        Stack<int> pending = new();
        pending.Push(start);
        while (pending.Count > 0)
        {
            int node = pending.Pop();
            if (node == goal)
            {
                return true;
            }

            if (!successors.TryGetValue(node, out List<int>? targets))
            {
                continue;
            }

            foreach (int target in targets)
            {
                if (seen.Add(target))
                {
                    pending.Push(target);
                }
            }
        }

        return false;
    }
}
