using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // For each top-level function registered for reuse specialization, the binding each name its body
    // reads resolved to where the function was defined. The specialization is lowered, and its
    // captures resolved, in the scope of the call that asks for it, so a caller binding of the same
    // name (a local let, a parameter, a pattern binder) would otherwise stand in for the top-level
    // value the function reads; such a call stays an ordinary call
    // (GRC_NO_SPECIALIZABLEREFERENCEIDENTITY).
    private readonly Dictionary<string, Dictionary<string, TextSpan?>> _specializableReferenceSpans = new(StringComparer.Ordinal);

    private static bool SpecializableReferenceIdentityRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SPECIALIZABLEREFERENCEIDENTITY") is null;

    // Called while a top-level definition is lowered; the function's own name is its self reference.
    private void RecordSpecializableReferences(string name)
    {
        if (_lambdaDepth != 0
            || !_specializableFunctions.TryGetValue(name, out (Expr.Lambda Lambda, string LinearParam, int ArgCount) spec))
        {
            return;
        }

        Dictionary<string, TextSpan?> spans = new(StringComparer.Ordinal);
        foreach (string reference in FreeVars(spec.Lambda, new HashSet<string>(StringComparer.Ordinal) { name }))
        {
            spans[reference] = Lookup(reference)?.DefinitionSpan;
        }

        _specializableReferenceSpans[name] = spans;
    }

    private bool SpecializableReferencesResolveToDefinitionScope(string name)
    {
        if (!SpecializableReferenceIdentityRuleEnabled
            || !_specializableReferenceSpans.TryGetValue(name, out Dictionary<string, TextSpan?>? spans))
        {
            return true;
        }

        foreach ((string reference, TextSpan? recorded) in spans)
        {
            if (Lookup(reference) is { } binding
                && (recorded is not { } definition
                    || binding.DefinitionSpan is not { } span
                    || !span.Equals(definition)))
            {
                return false;
            }
        }

        return true;
    }
}
