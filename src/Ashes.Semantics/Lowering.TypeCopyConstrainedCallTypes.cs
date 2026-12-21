using Ashes.Frontend;

namespace Ashes.Semantics;

// A type copy (a function lowered again at a call's types, its call keys suffixed by its pin scope)
// calling a constrained function with arguments that are themselves calls (`merge(of2(...))` inside
// a full copy of `keptText`): the call settles the candidate's parameter types only from the types
// the discovery pass proved for it, and the discovery pass lowers no copy, so it proved them for the
// shared body's call alone. The copy's call stayed a dictionary call whose evidence stages and
// abstract values stay outside the reference-counting contract, where the shared body's call ran
// the candidate's copy. A copy is an instance of the shared body, so a part the shared body's call
// settled is the same part in the copy: the copy's call reads the shared call's proven types when
// it has none of its own, and pins only their settled parts (GRC_NO_TYPECOPYCONSTRAINEDCALLTYPES).
public sealed partial class Lowering
{
    private List<TypeRef>? ProvenConstrainedCallTypes(Expr rootExpression, int argumentCount)
    {
        if (CallResultTypeKey(rootExpression, argumentCount) is { } key
            && _provenConstrainedCallTypes.TryGetValue(key, out List<TypeRef>? proven))
        {
            return proven;
        }

        TextSpan span = AstSpans.GetOrDefault(rootExpression);
        return _typeCopyPinScope.Length > 0
            && span.Length > 0
            && Environment.GetEnvironmentVariable("GRC_NO_TYPECOPYCONSTRAINEDCALLTYPES") is null
            && _provenConstrainedCallTypes.TryGetValue($"{span.Start}:{span.End}:{argumentCount}", out List<TypeRef>? shared)
                ? shared
                : null;
    }
}
