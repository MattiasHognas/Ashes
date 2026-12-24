using Ashes.Frontend;

namespace Ashes.Semantics;

// A match over a named value that holds a resource and has an owner in this function
// (`let opened = Ashes.IO.File.open(path) in match opened with | Ok(file) -> ..`). The arm used to
// take the resource over and close it at its end, and the value's owner was marked moved; a second
// match over the same value then bound the closed resource again, read from it and closed it a
// second time. When every arm only reads the resources it takes out (the first argument of a
// reading built-in, or an argument a named function is proven to borrow), the arms borrow them:
// their binders get no owner, the value keeps its own, and that owner closes the resource once at
// the end of its scope. An arm that closes, returns, stores, captures or hands on what it takes
// out, or a pattern the walk cannot see through, leaves the match as it was
// (GRC_NO_BORROWEDRESOURCEARM).
public sealed partial class Lowering
{
    private static bool BorrowedResourceArmEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDRESOURCEARM") is null;

    // The scrutinee expressions of the matches whose arms borrow, by reference.
    private readonly HashSet<Expr> _borrowedResourceScrutinees = new(ReferenceEqualityComparer.Instance);

    // Set while an arm is tested: an argument a named function is proven to borrow is a read too.
    private bool _borrowReadThroughProvenCallees;

    private bool ArmsBorrowOwnedResourceValue(Expr.Match match, TypeRef valueType)
    {
        if (!BorrowedResourceArmEnabled
            || _inCoroutineBody
            || match.Value is not Expr.Var scrutinee
            || LookupOwnedValue(scrutinee.Name) is not { IsResourceBearing: true, CapturedByClosure: false } owner
            || (owner.IsDropped && !owner.ReleasedOnSomePaths)
            || owner.FrameDepth != _lambdaDepth)
        {
            return false;
        }

        bool saved = _borrowReadThroughProvenCallees;
        _borrowReadThroughProvenCallees = true;
        try
        {
            List<bool?> arms = [.. match.Cases.Select(matchCase => ArmOnlyReadsItsResources(matchCase, scrutinee.Name, valueType))];
            if (arms.Contains(null))
            {
                _valuesWithUnreadArms.Add(owner);
                return false;
            }

            if (arms.Contains(false))
            {
                _valuesConsumedByAnArm.Add(owner);
                return false;
            }

            return true;
        }
        finally
        {
            _borrowReadThroughProvenCallees = saved;
        }
    }

    // True when the arm only reads the resources it takes out, false when it does more with one of
    // them, null when the walk cannot tell.
    private bool? ArmOnlyReadsItsResources(MatchCase matchCase, string scrutineeName, TypeRef valueType)
    {
        if (ExprMentionsName(matchCase.Body, scrutineeName, 0)
            || (matchCase.Guard is not null && ExprMentionsName(matchCase.Guard, scrutineeName, 0)))
        {
            return null;
        }

        var resourceBinders = new List<string>();
        if (CollectResourceBinders(matchCase.Pattern, valueType, resourceBinders))
        {
            return resourceBinders.All(binder => ArmOnlyReads(matchCase, binder));
        }

        // A pattern the walk cannot type: an arm that only reads every name it binds reads its
        // resources too.
        return ReusedResourceValueArmEnabled && PatternBindings(matchCase.Pattern).All(binder => ArmOnlyReads(matchCase, binder))
            ? true
            : null;
    }

    private bool ArmOnlyReads(MatchCase matchCase, string binder)
        => ParamUsedOnlyAsBorrowRead(matchCase.Body, binder)
            && (matchCase.Guard is null || ParamUsedOnlyAsBorrowRead(matchCase.Guard, binder));

    private static bool ConsumedResourceValueMatchDiagnosticEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSUMEDRESOURCEVALUEMATCH") is null;

    // The owners of the values an arm of an earlier match consumed: it closed a resource it took
    // out, returned it, stored it, let a function capture it or handed it on.
    private readonly HashSet<OwnershipInfo> _valuesConsumedByAnArm = new(ReferenceEqualityComparer.Instance);

    // A body lowered a second time (a helper inlined into a loop) reports its match once.
    private readonly HashSet<TextSpan> _reportedConsumedValueMatches = [];

    // A second match over such a value would bind a resource that is closed or belongs to something
    // else, and its arm would close it again: a use after move, as for a resource binding.
    private void ReportMatchOfConsumedResourceValue(Expr scrutinee)
    {
        if (ConsumedResourceValueMatchDiagnosticEnabled
            && scrutinee is Expr.Var named
            && LookupOwnedValue(named.Name) is { IsResourceBearing: true, ReleaseKind: ResourceReleaseKind.Moved } owner
            && _valuesConsumedByAnArm.Contains(owner)
            && _reportedConsumedValueMatches.Add(GetSpan(scrutinee)))
        {
            ReportResourceUseAfterRelease(GetSpan(scrutinee), named.Name, owner);
        }
    }

    // The binders of the pattern whose value holds a resource; false for a shape or a type the walk
    // cannot see through.
    private bool CollectResourceBinders(Pattern pattern, TypeRef type, List<string> binders)
    {
        TypeRef pruned = Prune(type);
        switch (pattern)
        {
            case Pattern.Wildcard or Pattern.IntLit or Pattern.StrLit or Pattern.RuneLit or Pattern.BoolLit:
                return true;
            case Pattern.Var binder:
                if (pruned is TypeRef.TVar)
                {
                    return false;
                }

                if (GetResourceTypeName(pruned) is not null || IsResourceBearing(pruned))
                {
                    binders.Add(binder.Name);
                }

                return true;
            case Pattern.Tuple tuple when pruned is TypeRef.TTuple tupleType && tupleType.Elements.Count == tuple.Elements.Count:
                return tuple.Elements.Select((element, index) => (element, index))
                    .All(part => CollectResourceBinders(part.element, tupleType.Elements[part.index], binders));
            case Pattern.Or alternatives:
                return alternatives.Alternatives.All(alternative => CollectResourceBinders(alternative, type, binders));
            case Pattern.Record record when pruned is TypeRef.TNamedType recordType && recordType.Symbol.Constructors.Count == 1:
                ConstructorSymbol recordConstructor = recordType.Symbol.Constructors[0];
                List<string> fieldNames = [.. recordConstructor.DeclaringSyntax.FieldNames];
                return record.Fields.All(field =>
                    fieldNames.FindIndex(name => string.Equals(name, field.Name, StringComparison.Ordinal)) is >= 0 and int index
                    && index < recordConstructor.Arity
                    && CollectResourceBinders(field.Pattern, InstantiateConstructorParameterType(recordConstructor, index, recordType), binders));
            case Pattern.Constructor constructorPattern when pruned is TypeRef.TNamedType named:
                ConstructorSymbol? constructor = named.Symbol.Constructors.FirstOrDefault(
                    candidate => string.Equals(candidate.Name, constructorPattern.Name, StringComparison.Ordinal));
                return constructor is not null
                    && constructor.Arity == constructorPattern.Patterns.Count
                    && constructorPattern.Patterns.Select((field, index) => (field, index))
                        .All(part => CollectResourceBinders(
                            part.field, InstantiateConstructorParameterType(constructor, part.index, named), binders));
            default:
                return false;
        }
    }

    // True for an argument that is the tested name itself, handed to a named function proven to
    // only read that parameter.
    private bool IsProvenBorrowedArgument(Expr root, Expr argument, int argumentIndex, string name)
        => _borrowReadThroughProvenCallees
            && root is Expr.Var callee
            && !string.Equals(callee.Name, name, StringComparison.Ordinal)
            && argument is Expr.Var passed
            && string.Equals(passed.Name, name, StringComparison.Ordinal)
            && CalleeParamBorrowsOnly(root, argumentIndex);

    // An arm that borrows gives the resources it takes out no owner: the value's owner closes them.
    // An arm over a value nothing here owns, or over one that is used again and whose arms the walk
    // could not read, gives them none either, unless a function of the arm captures the binder and
    // so holds the resource from then on; over a parameter only where each call hands its value over
    // for good (Lowering.HandedOverResourceValue.cs).
    private bool IsBorrowedResourceBinder(Expr matchValue, string binder, TypeRef binderType, Expr armBody)
        => (GetResourceTypeName(binderType) is not null || IsResourceBearing(binderType))
            && (_borrowedResourceScrutinees.Contains(matchValue)
                || (_unclosedResourceScrutinees.Contains(matchValue) && !(SomeLambdaMentions(armBody, binder, 0) && ArmFunctionsMayHoldResources(matchValue))));
}
