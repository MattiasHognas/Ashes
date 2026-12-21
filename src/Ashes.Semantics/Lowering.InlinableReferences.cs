using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // For each inlinable helper, the binding each name its body reads resolved to where the helper was
    // defined (null: none, or one without a definition span). An inlined body is lowered in the
    // caller's scope, so a caller binding of the same name (a local let, a parameter, a pattern
    // binder) would otherwise stand in for the top-level value the helper reads; such a call stays an
    // ordinary call (GRC_NO_INLINABLEREFERENCEIDENTITY).
    private readonly Dictionary<string, Dictionary<string, TextSpan?>> _inlinableReferenceSpans = new(StringComparer.Ordinal);

    private static bool InlinableReferenceIdentityRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INLINABLEREFERENCEIDENTITY") is null;

    // Recorded while the helper's own defining let is in scope: a read of the helper's own name names
    // an earlier binding that is no longer visible here, so it is recorded as unresolvable.
    private void RecordInlinableReferences(string name)
    {
        if (!_inlinableFunctions.TryGetValue(name, out (IReadOnlyList<string> Params, Expr Body) helper))
        {
            return;
        }

        Dictionary<string, TextSpan?> spans = new(StringComparer.Ordinal);
        foreach (string reference in FreeVars(helper.Body, [.. helper.Params]))
        {
            spans[reference] = string.Equals(reference, name, StringComparison.Ordinal)
                ? null
                : Lookup(reference)?.DefinitionSpan;
        }

        _inlinableReferenceSpans[name] = spans;
    }

    private bool InlinableReferencesResolveToDefinitionScope(string name)
    {
        if (!InlinableReferenceIdentityRuleEnabled
            || !_inlinableReferenceSpans.TryGetValue(name, out Dictionary<string, TextSpan?>? spans))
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
