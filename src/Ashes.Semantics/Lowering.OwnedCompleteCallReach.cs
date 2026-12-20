using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The owned complete call reach (GRC_NO_OWNEDCOMPLETECALLREACH), read by a let-scoped settlement of
/// the taken-over record. A function whose result is of the contract's types returns it retained or
/// normalized: a reference-counted value is kept whole with its own references, and an arena value is
/// copied cell by cell with each field retained when reference-counted and copied otherwise. A part of
/// an argument the result holds is then held by a reference or a copy of the result's own, so a call
/// to such a function does not reach that argument, provided every type the result can hold a part of
/// the argument at is one whose copy is complete by construction: a string, or a tuple or single
/// constructor record of scalars, strings and such records, or (GRC_NO_OWNEDADMISSIBLECALLREACH) any
/// type the contract admits with no type variable, lists, variants and recursive types included. The
/// types the result can hold a part of the argument at are the heap types both the result's type and
/// the argument's type can hold, so the rule needs no reach path. A type variable or a function in the
/// result's type, a function in the argument's type, or a type the contract does not admit among the
/// types both can hold declines.
/// </summary>
public sealed partial class Lowering
{
    private static bool OwnedCompleteCallReachRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDCOMPLETECALLREACH") is null;

    private static bool OwnedAdmissibleCallReachRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDADMISSIBLECALLREACH") is null;

    // A type the contract admits, with no type variable: the result's normalization retains each
    // reference-counted value whole and copies each arena cell with every field normalized in turn,
    // lists, variants and recursive types included, so the result owns all it keeps of such a type.
    // A result kept as it is, being reference-counted already, relies on the invariant that a counted
    // value holds only counted or immortal parts, never an arena cell.
    private bool IsOwnedNormalizedCopyType(TypeRef type)
        => OwnedAdmissibleCallReachRuleEnabled
            && !MentionsTypeVariable(type)
            && IsGeneralRcAdmissible(type);

    // The result type of each function noted as owning its result, by label.
    private readonly Dictionary<string, TypeRef> _generalRcOwnedResultTypes = new(StringComparer.Ordinal);

    // Set while the record reach of a let-scoped settlement is computed.
    private bool _maOwnedCompleteCalls;

    // A result type is noted only for a function lowered with no trait constraint over a type variable
    // in scope: a constraint on a concrete type gives the function no operation on its variables.
    private void NoteOwnedContractResultType(string label, TypeRef resultType)
    {
        if (_traitConstraintScopes.All(scope => scope.Constraints.TrueForAll(constraint => !constraint.TypeArgs.Any(MentionsTypeVariable))))
        {
            _generalRcOwnedResultTypes[label] = resultType;
        }
    }

    private bool MentionsTypeVariable(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TVar or TypeRef.TTypeParam => true,
            TypeRef.TList list => MentionsTypeVariable(list.Element),
            TypeRef.TTuple tuple => tuple.Elements.Any(MentionsTypeVariable),
            TypeRef.TNamedType named => named.TypeArgs.Any(MentionsTypeVariable),
            TypeRef.TFun function => MentionsTypeVariable(function.Arg) || MentionsTypeVariable(function.Ret),
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TRune or TypeRef.TBool => false,
            _ => true,
        };

    private Dictionary<FuncKey, List<string>>? _maLabelsByFunction;
    private int _maLabelsByFunctionCount = -1;

    // The result types of every label the function was lowered under, each read at the stage that
    // returns the function's result, when each one owns its result; null when the function has no label
    // or one of them does not.
    private List<TypeRef>? OwnedContractResultTypes(FuncKey function)
    {
        if (_maLabelsByFunction is null || _maLabelsByFunctionCount != _functionKeyByLabel.Count)
        {
            _maLabelsByFunction = [];
            foreach ((string label, FuncKey key) in _functionKeyByLabel)
            {
                if (!_maLabelsByFunction.TryGetValue(key, out List<string>? labels))
                {
                    labels = [];
                    _maLabelsByFunction[key] = labels;
                }

                labels.Add(label);
            }

            _maLabelsByFunctionCount = _functionKeyByLabel.Count;
        }

        if (!_maLabelsByFunction.TryGetValue(function, out List<string>? functionLabels))
        {
            return null;
        }

        List<TypeRef> types = [];
        foreach (string registered in functionLabels)
        {
            string label = registered;
            for (int stage = 0; stage < 64 && _functionReturnedClosureLabels.TryGetValue(label, out string? next); stage++)
            {
                label = next;
            }

            if (!_generalRcOwnedResultLabels.Contains(label) || !_generalRcOwnedResultTypes.TryGetValue(label, out TypeRef? type))
            {
                return null;
            }

            types.Add(type);
        }

        return types;
    }

    // Whether the call's result, of one of these types, holds what it holds of the argument by its own
    // reference or copy.
    private bool OwnedCallResultCopiesArgument(List<TypeRef>? resultTypes, Expr argument)
        => resultTypes is not null
            && _argumentTypes.TryGetValue(argument, out TypeRef? argumentType)
            && resultTypes.TrueForAll(resultType => ResultCopiesWhatItHoldsOf(resultType, argumentType));

    private bool ResultCopiesWhatItHoldsOf(TypeRef resultType, TypeRef argumentType)
    {
        Dictionary<string, TypeRef> resultHeld = new(StringComparer.Ordinal);
        Dictionary<string, TypeRef> argumentHeld = new(StringComparer.Ordinal);
        if (!CollectHeldHeapTypes(resultType, resultHeld, variablesHold: true) || !CollectHeldHeapTypes(argumentType, argumentHeld, variablesHold: false))
        {
            return false;
        }

        foreach ((string name, TypeRef type) in resultHeld)
        {
            if (argumentHeld.ContainsKey(name) && !IsCompleteCopyType(type, []) && !IsOwnedNormalizedCopyType(type))
            {
                return false;
            }
        }

        return true;
    }

    // Adds every heap type a value of this type can hold, its own included; false when one cannot be
    // named: a function, a resource, a type this walk does not read, or a type variable that may hold
    // a value. A variable of the argument holds nothing the result can name: the callee was lowered
    // with no trait constraint in scope, so a variable-free result type cannot take a value from it.
    private bool CollectHeldHeapTypes(TypeRef type, Dictionary<string, TypeRef> held, bool variablesHold)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned) || (!variablesHold && pruned is TypeRef.TVar or TypeRef.TTypeParam))
        {
            return true;
        }

        switch (pruned)
        {
            case TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt:
                held[Pretty(pruned)] = pruned;
                return true;
            case TypeRef.TList list:
                return !held.TryAdd(Pretty(pruned), pruned) || CollectHeldHeapTypes(list.Element, held, variablesHold);
            case TypeRef.TTuple tuple:
                return !held.TryAdd(Pretty(pruned), pruned) || tuple.Elements.All(element => CollectHeldHeapTypes(element, held, variablesHold));
            case TypeRef.TNamedType named when !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name) && !IsNonRegularRecursiveType(named):
                return !held.TryAdd(Pretty(pruned), pruned)
                    || named.Symbol.Constructors.All(constructor => Enumerable.Range(0, constructor.Arity)
                        .All(index => CollectHeldHeapTypes(InstantiateConstructorParameterType(constructor, index, named), held, variablesHold)));
            default:
                return false;
        }
    }

    // A type whose copy is complete by construction: a scalar, a string, or a tuple or single
    // constructor record of such types, none recursive.
    private bool IsCompleteCopyType(TypeRef type, HashSet<string> path)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned) || pruned is TypeRef.TStr)
        {
            return true;
        }

        switch (pruned)
        {
            case TypeRef.TTuple tuple:
                return tuple.Elements.All(element => IsCompleteCopyType(element, path));
            case TypeRef.TNamedType { Symbol.Constructors.Count: 1 } named when !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name) && !IsNonRegularRecursiveType(named):
                string key = Pretty(named);
                if (!path.Add(key))
                {
                    return false;
                }

                ConstructorSymbol constructor = named.Symbol.Constructors[0];
                bool complete = Enumerable.Range(0, constructor.Arity)
                    .All(index => IsCompleteCopyType(InstantiateConstructorParameterType(constructor, index, named), path));
                path.Remove(key);
                return complete;
            default:
                return false;
        }
    }
}
