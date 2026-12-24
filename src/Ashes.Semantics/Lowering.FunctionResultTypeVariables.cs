using Ashes.Frontend;

namespace Ashes.Semantics;

// `let ans i st = match st with | (k, s, _) -> (k, s, [])`: the type of `ans` has a variable for the
// element of the list, which stands in no parameter. The function is generic in it, but nothing a
// caller hands over can become such an element, so every value the function answers is without one:
// an empty list, an error without its other side. A function answering a call of `ans` held a result
// whose type still had the variable, a type without a known layout, so it could neither copy the
// result nor release its argument whole. The variable is taken to be the type its uses settle on
// (Lowering.ResultVariableUses.cs), or Int where none does, inside the function, as one only a
// binding of a value generalizes is (Lowering.ValueTypeVariables.cs), and the function's binding
// generalizes it again (GRC_NO_FUNCTIONRESULTVARIABLEPIN). A variable of a parameter, of a
// parameter of a function in the result, of a type with a function in its fields, of a capability or
// of a trait goal stays open, and so does a result that is a bare variable.
public sealed partial class Lowering
{
    private static bool FunctionResultVariablePinEnabled
        => ValueTypeVariablePinEnabled && Environment.GetEnvironmentVariable("GRC_NO_FUNCTIONRESULTVARIABLEPIN") is null;

    // The callee as the source names it: a call routed to a copy of a generic function has a root of
    // its own, which stands nowhere in the source, so its site would not be found again.
    private Expr WrittenCallRoot(Expr rootExpr)
        => FunctionResultVariablePinEnabled
            && rootExpr is Expr.Var routed
            && _routedRootOrigins.TryGetValue(routed.Name, out Expr? origin)
                ? origin
                : rootExpr;

    private const int ValueReadSiteCount = -5;

    // A read of a generalized value (`given (x) -> st`, st holding an empty list) and an empty list
    // literal have a variable of their own, which is taken to be Int where nothing settles it.
    private void RecordOrPinValueType(Expr expression, TypeRef type)
    {
        if (FunctionResultVariablePinEnabled && Prune(type) is not TypeRef.TFun)
        {
            RecordOrPinCallResultType(expression, ValueReadSiteCount, type);
        }
    }

    private TypeRef InstantiateValueRead(Expr.Var reference, TypeScheme scheme)
    {
        TypeRef type = Instantiate(scheme);
        RecordOrPinValueType(reference, type);
        return type;
    }

    // A constructor's type where it is written: `None`, `Error(e)` and `Held(texts = ts, open = None)`
    // leave a variable open as an empty list does.
    private TypeRef.TNamedType InstantiateWrittenAdtType(ConstructorSymbol constructor, Expr? written)
    {
        TypeRef.TNamedType type = InstantiateAdtType(constructor);
        if (written is not null)
        {
            RecordOrPinValueType(written, type);
        }

        return type;
    }

    // The empty list a literal's cells end in, or the whole literal without elements.
    private (int Temp, TypeRef Type) LowerListLiteralEnd(Expr.ListLit list, TypeRef elementType)
    {
        (int temp, TypeRef type) = LowerEmptyList();
        Unify(type, new TypeRef.TList(elementType));
        if (list.Elements.Count == 0)
        {
            RecordOrPinValueType(list, type);
        }

        return (temp, type);
    }

    // Whether the site takes the type the discovery pass proved. A body lowered in place of a call,
    // or for one caller's types, is not the function the variable was generalized by: its caller may
    // want the result at another type. A value's own site takes a stand-in alone.
    private bool TakesProvenType(string key, int argumentCount, TypeRef proven)
    {
        if (!FunctionResultVariablePinEnabled)
        {
            return true;
        }

        if (argumentCount == ValueReadSiteCount && !HoldsStandIn(proven, _shownVariables.ContainsKey))
        {
            return IsOpenResultCopySite(_typeCopyPinScope);
        }

        if (!HoldsStandIn(proven, _shownVariables.ContainsKey))
        {
            return true;
        }

        if (_takesNoStandIns
            || ((_inliningInProgress.Count > 0 || _inSpecialization) && HoldsStandIn(proven, _valueStandIns.Contains)))
        {
            return false;
        }

        _ = _sitesTakingStandIns.Add(key);
        return true;
    }

    // A site is lowered once for the function and again for each copy of it: the discovery pass met
    // `None :: initial(n - 1)` with the variable `initial` generalizes and, in a copy, with one
    // nothing generalizes. The stand-in the binding generalizes again is the one to keep: with the
    // other the function's own type was closed, and its callers could not use it at theirs. Null for
    // two types that are apart.
    private TypeRef? CommonProvenType(TypeRef first, TypeRef second)
    {
        if (_valueStandIns.Contains(first))
        {
            return _standIns.Contains(second) || TypesStructurallyEqual(first, second) ? first : null;
        }

        if (_valueStandIns.Contains(second))
        {
            return _standIns.Contains(first) || TypesStructurallyEqual(first, second) ? second : null;
        }

        return (first, second) switch
        {
            (TypeRef.TList left, TypeRef.TList right) => CommonProvenType(left.Element, right.Element) is { } element ? new TypeRef.TList(element) : null,
            (TypeRef.TTuple left, TypeRef.TTuple right) => CommonProvenParts(left.Elements, right.Elements) is { } elements ? new TypeRef.TTuple(elements) : null,
            (TypeRef.TNamedType left, TypeRef.TNamedType right) when string.Equals(left.Symbol.Name, right.Symbol.Name, StringComparison.Ordinal)
                => CommonProvenParts(left.TypeArgs, right.TypeArgs) is { } arguments ? new TypeRef.TNamedType(right.Symbol, arguments) : null,
            _ => TypesStructurallyEqual(first, second) ? second : null,
        };
    }

    private TypeRef[]? CommonProvenParts(IReadOnlyList<TypeRef> first, IReadOnlyList<TypeRef> second)
    {
        if (first.Count != second.Count)
        {
            return null;
        }

        TypeRef[] parts = new TypeRef[first.Count];
        for (int index = 0; index < parts.Length; index++)
        {
            if (CommonProvenType(first[index], second[index]) is not { } common)
            {
                return null;
            }

            parts[index] = common;
        }

        return parts;
    }

    // Every stand-in of the discovery pass, by reference.
    private readonly HashSet<TypeRef> _standIns = new(ReferenceEqualityComparer.Instance);

    // The discovery pass's stand-ins in this pass's own types: one for each, since a stand-in is told
    // from another value of its type by reference.
    private readonly Dictionary<TypeRef, TypeRef> _translatedStandIns = new(ReferenceEqualityComparer.Instance);

    private TypeRef? TranslateStandIn(TypeRef standIn)
    {
        if (_translatedStandIns.TryGetValue(standIn, out TypeRef? known))
        {
            return known;
        }

        if (TranslateProvenParts(standIn) is not { } translated)
        {
            return null;
        }

        _translatedStandIns[standIn] = translated;
        _shownVariables[translated] = _shownVariables[standIn];
        if (_valueStandIns.Contains(standIn))
        {
            _ = _valueStandIns.Add(translated);
        }

        if (_dispatchSlotStandIns.Contains(standIn))
        {
            _ = _dispatchSlotStandIns.Add(translated);
        }

        return translated;
    }

    // The sites that took a stand-in for a variable, and whether this lowering takes none.
    private readonly HashSet<string> _sitesTakingStandIns = new(StringComparer.Ordinal);

    private bool _takesNoStandIns;

    // A stand-in no caller's type agrees with must not refuse the program: a lowering that took some
    // and reports an error the discovery pass did not is given up, and the program is lowered again
    // with every such variable left open. An error that goes away with them is a fault of the rule,
    // named by the assertion.
    private bool StandInsFailed(int errorsBefore)
        => _sitesTakingStandIns.Count > 0 && _diag.StructuredErrors.Count > errorsBefore;

    private IrProgram LowerAgainWithoutStandIns(Program program, int errorsBefore, Func<Lowering> createRelowering)
    {
        TraceLocalFunction("stand-ins given up", string.Join(", ", _sitesTakingStandIns), _diag.StructuredErrors[errorsBefore].Message);
        _diag.TruncateTo(errorsBefore);
        Lowering open = createRelowering();
        open._takesNoStandIns = true;
        IrProgram lowered = open.Lower(program);
        System.Diagnostics.Debug.Assert(
            open._diag.StructuredErrors.Count > 0,
            $"A type variable was taken to be Int where a use has another type: {string.Join(", ", _sitesTakingStandIns)}");
        foreach (DiagnosticEntry error in open._diag.StructuredErrors)
        {
            _diag.Error(error.Span, error.Message, error.Code);
        }

        return lowered;
    }

    private static bool HoldsStandIn(TypeRef type, Func<TypeRef, bool> isStandIn)
        => isStandIn(type) || type switch
        {
            TypeRef.TList list => HoldsStandIn(list.Element, isStandIn),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsStandIn(element, isStandIn)),
            TypeRef.TNamedType named => named.TypeArgs.Any(argument => HoldsStandIn(argument, isStandIn)),
            _ => false,
        };

    // Notes a function's quantified variables: those of its result alone with the ones of values.
    private void NoteFunctionQuantifiedVariables(TypeScheme scheme)
    {
        IEnumerable<int> variables = scheme.Quantified.Select(variable => variable.Id);
        if (!FunctionResultVariablePinEnabled || Prune(scheme.Body) is not TypeRef.TFun)
        {
            _quantifiedVariables.UnionWith(variables);
            return;
        }

        _valueQuantifiedVariables.UnionWith(variables);
        _resultQuantifiedVariables.UnionWith(variables);
        NoteVariablesOutsideLists(scheme.Body);
        NoteFunctionVariablesOfValue(scheme.Body);
    }

    // The variables functions generalize, in the discovery pass.
    private readonly HashSet<int> _resultQuantifiedVariables = [];

    private void NoteFunctionParameterVariables(TypeRef.TFun function)
    {
        FtvType(function.Arg, _quantifiedVariables);
        if (function.Row is not null)
        {
            FtvType(function.Row, _quantifiedVariables);
        }
    }

    // A function's type with a variable of its own for each stand-in of its result.
    private TypeRef ReopenResultStandIns(TypeRef type)
        => FunctionResultVariablePinEnabled && _valueStandIns.Count > 0 && Prune(type) is TypeRef.TFun
            ? ReopenValueStandIns(type, new Dictionary<TypeRef, TypeRef>(ReferenceEqualityComparer.Instance))
            : type;
}
