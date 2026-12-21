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
}
