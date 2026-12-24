namespace Ashes.Semantics;

// `(None, "b" :: ts) :: built(n - 1)`, read as a list of `(Maybe(Str), List(Str))`: no text is ever
// behind the None, but the texts beside it are there, and who releases them is agreed on by the
// type. A function compiled for `Maybe(Int)` handed its answer over by other rules than its caller
// took it by. So what a variable of a function's result stands for inside the function is the type
// its uses give it: the variables an instantiation ties to one another (the function's, the one of
// a caller handing the answer on, the one of a read nothing settles) form a class, and take the one
// type every use of the class settled on, or Int where none did. Where two uses differ (but for the
// element of an empty list), or one is a closure, a resource or a type with a variable in it, no
// type is right for all of them and the function's variable stays open.
public sealed partial class Lowering
{
    // The type each variable of a class with one use takes, in the discovery pass.
    private readonly Dictionary<int, TypeRef> _typesOfResultVariables = [];

    // Fills the types and answers the functions' variables that stay open.
    private HashSet<int> SettleResultVariables(HashSet<int> generalized)
    {
        _typesOfResultVariables.Clear();
        HashSet<int> open = [];
        if (!FunctionResultVariablePinEnabled || _resultQuantifiedVariables.Count == 0)
        {
            return open;
        }

        VariableClasses classes = new();
        List<(int Variable, TypeRef? Type)> uses = [];
        foreach ((int quantified, TypeRef instance) in _quantifiedInstantiations)
        {
            if (!_valueQuantifiedVariables.Contains(quantified)
                || Prune(new TypeRef.TVar(quantified)) is not TypeRef.TVar { Id: var variable }
                || generalized.Contains(variable))
            {
                continue;
            }

            TypeRef resolved = PruneConstraintType(instance);
            if (resolved is TypeRef.TVar used && !generalized.Contains(used.Id))
            {
                classes.Join(variable, used.Id);
            }
            else
            {
                uses.Add((variable, IsTypeOfPlainData(resolved) ? resolved : null));
            }
        }

        Dictionary<int, TypeRef?> settled = SettledClasses(classes, uses);
        List<int> members = [.. classes.Members, .. settled.Keys];
        NoteUniformlyUsedVariables(classes, uses, members);
        foreach (int variable in members)
        {
            if (settled.TryGetValue(classes.RootOf(variable), out TypeRef? type) && type is not null)
            {
                _typesOfResultVariables[variable] = type;
            }
        }

        foreach (int quantified in _resultQuantifiedVariables)
        {
            if (Prune(new TypeRef.TVar(quantified)) is TypeRef.TVar { Id: var variable }
                && settled.TryGetValue(classes.RootOf(variable), out TypeRef? type)
                && type is null)
            {
                _ = open.Add(variable);
            }
        }

        return open;
    }

    // The type of each class with a use, by its root; null for one no type serves.
    private Dictionary<int, TypeRef?> SettledClasses(VariableClasses classes, List<(int Variable, TypeRef? Type)> uses)
    {
        HashSet<int> outsideLists = [];
        foreach (int noted in _variablesOutsideLists)
        {
            if (Prune(new TypeRef.TVar(noted)) is TypeRef.TVar { Id: var variable })
            {
                _ = outsideLists.Add(classes.RootOf(variable));
            }
        }

        Dictionary<int, TypeRef?> settled = [];
        foreach ((int variable, TypeRef? type) in uses)
        {
            int root = classes.RootOf(variable);
            settled[root] = settled.TryGetValue(root, out TypeRef? earlier) ? CommonUse(earlier, type, !outsideLists.Contains(root)) : type;
        }

        return settled;
    }

    // `let q = (k, s, []) in let recursive inner j (a: (Int, Str, List(Str))) = .. q ..`: the value is
    // built as its one use takes it, a counted tuple with an owner. Generalized again, the name had a
    // type without a layout, and the owner's release released nothing. A variable of a value every
    // use of whose class is of one type keeps that type in the binding too
    // (GRC_NO_UNIFORMVALUEVARIABLE); a function's variable is generalized again as before.
    private readonly HashSet<int> _uniformlyUsedVariables = [];

    private bool StandsForItsOnlyUse(int variable)
        => _uniformlyUsedVariables.Contains(variable)
            && Environment.GetEnvironmentVariable("GRC_NO_UNIFORMVALUEVARIABLE") is null;

    private void NoteUniformlyUsedVariables(VariableClasses classes, List<(int Variable, TypeRef? Type)> uses, IEnumerable<int> variables)
    {
        _uniformlyUsedVariables.Clear();
        HashSet<int> uniform = UniformlyUsedClasses(classes, uses);
        _uniformlyUsedVariables.UnionWith(variables.Where(variable => uniform.Contains(classes.RootOf(variable))));
        foreach (int quantified in _resultQuantifiedVariables)
        {
            if (Prune(new TypeRef.TVar(quantified)) is TypeRef.TVar { Id: var variable })
            {
                _ = _uniformlyUsedVariables.Remove(variable);
            }
        }
    }

    private HashSet<int> UniformlyUsedClasses(VariableClasses classes, List<(int Variable, TypeRef? Type)> uses)
    {
        Dictionary<int, TypeRef> types = [];
        HashSet<int> uniform = [];
        foreach ((int variable, TypeRef? type) in uses)
        {
            int root = classes.RootOf(variable);
            if (type is null || (types.TryGetValue(root, out TypeRef? earlier) && !TypesStructurallyEqual(earlier, type)))
            {
                _ = uniform.Remove(root);
                types[root] = new TypeRef.TNever();
            }
            else if (types.TryAdd(root, type))
            {
                _ = uniform.Add(root);
            }
        }

        return uniform;
    }

    private bool IsTypeOfPlainData(TypeRef type)
        => IsPinnableType(type)
            && !DeclaresFunctionField(type, new HashSet<string>(StringComparer.Ordinal))
            && !IsResourceBearing(type);

    // Two scalars are the same word to whoever holds them. A variable that is nothing but the element
    // of lists (`(k, s, [])`) stands for lists that are empty, which are held, copied and released
    // alike whatever plain data they are lists of: Int serves every use.
    private TypeRef? CommonUse(TypeRef? first, TypeRef? second, bool onlyListElement)
    {
        if (first is null || second is null)
        {
            return null;
        }

        if (TypesStructurallyEqual(first, second) || (CanArenaReset(first) && CanArenaReset(second)))
        {
            return first;
        }

        return onlyListElement ? new TypeRef.TInt() : null;
    }

    // The variables of functions' results that stand elsewhere than as the element of a list, such as
    // in a constructor's type: a `Maybe(Int)` and a `Maybe(Str)` are handed over by different rules.
    private readonly HashSet<int> _variablesOutsideLists = [];

    private void NoteVariablesOutsideLists(TypeRef type)
    {
        switch (Prune(type))
        {
            case TypeRef.TList list when Prune(list.Element) is TypeRef.TVar:
                break;
            case TypeRef.TList list:
                NoteVariablesOutsideLists(list.Element);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    NoteVariablesOutsideLists(element);
                }

                break;
            case TypeRef.TFun function:
                NoteVariablesOutsideLists(function.Ret);
                break;
            case TypeRef other:
                FtvType(other, _variablesOutsideLists);
                break;
        }
    }

    private sealed class VariableClasses
    {
        private readonly Dictionary<int, int> _parents = [];

        public IEnumerable<int> Members => _parents.Keys;

        public int RootOf(int variable)
        {
            int root = variable;
            while (_parents.TryGetValue(root, out int parent) && parent != root)
            {
                root = parent;
            }

            while (_parents.TryGetValue(variable, out int next) && next != root)
            {
                _parents[variable] = root;
                variable = next;
            }

            return root;
        }

        public void Join(int first, int second)
        {
            int left = RootOf(first);
            int right = RootOf(second);
            _parents[left] = right;
            _parents[right] = right;
        }
    }
}
