using Ashes.Frontend;

namespace Ashes.Semantics;

// The members of a recursive group are monomorphic to one another, so a member's parameters have
// the types its earlier siblings' calls gave the member's group type. Without an annotation they
// were met with that type only after the member's body was lowered, so the body decided layouts
// and ownership over variables (`rewriteFields child fields` saw `fields` as a variable although
// `rewrite` had passed it a list of pairs). The group type now seeds the parameters as an
// annotation does; the unification is the one inference performs after the body anyway
// (GRC_NO_RECURSIVEGROUPPARAMSEED).
public sealed partial class Lowering
{
    private static bool RecursiveGroupParameterSeedEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RECURSIVEGROUPPARAMSEED") is null;

    private List<TypeRef>? SeedRecursiveGroupMemberParameters(Expr value, TypeRef? annotated, TypeRef? groupType)
    {
        if (value is not Expr.Lambda lambda)
        {
            return null;
        }

        if (annotated is not null)
        {
            return PeelAnnotationParamTypes(annotated, CountLambdaChain(lambda));
        }

        return groupType is not null && RecursiveGroupParameterSeedEnabled
            ? PeelAnnotationParamTypes(groupType, CountLambdaChain(lambda))
            : null;
    }

    // The dispatch loop of a group whose members call each other in tail position holds the members'
    // bodies once more, behind parameters of its own that carry none of the annotations. A record
    // update cannot be lowered before the type of its target is known, so `st with name = ..` on
    // `(st: Rec)` was refused there, though the member itself had been accepted. The types of the
    // slots are known, since the members were lowered before the loop, and in a group with a record
    // update its record slots take them. The other slots keep the type their first use gives them:
    // the ownership of what they hold is decided on it
    // (GRC_NO_DISPATCHPARAMETERSEED).
    private (int Temp, TypeRef Type) LowerMutualRecursionDispatch(
        Expr.Lambda dispatch,
        IReadOnlyList<TypeRef> slotTypes,
        Func<(int Temp, TypeRef Type)> lower)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_DISPATCHPARAMETERSEED") is not null || !HoldsRecordUpdate(dispatch))
        {
            return lower();
        }

        var saved = (_annotationParamTypes, _annotationParamCursor, _annotationTargetLambda);
        _annotationParamTypes = [new TypeRef.TInt(), .. slotTypes.Select(type => IsRecordType(type) ? type : NewTypeVar())];
        _annotationParamCursor = 0;
        _annotationTargetLambda = dispatch;
        (int Temp, TypeRef Type) lowered = lower();
        (_annotationParamTypes, _annotationParamCursor, _annotationTargetLambda) = saved;
        return lowered;
    }

    private static bool HoldsRecordUpdate(Expr expression)
    {
        if (expression is Expr.RecordUpdate)
        {
            return true;
        }

        if (expression is RecursiveGroupExpr group)
        {
            return group.Bindings.Any(binding => HoldsRecordUpdate(binding.Value)) || HoldsRecordUpdate(group.Body);
        }

        bool found = false;
        MapChildExpressions(expression, child =>
        {
            found = found || HoldsRecordUpdate(child);
            return child;
        });
        return found;
    }

    private bool IsRecordType(TypeRef type)
        => Prune(type) is TypeRef.TNamedType { Symbol.Constructors: [var constructor] }
            && constructor.DeclaringSyntax.FieldNames.Count > 0;
}
