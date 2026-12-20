using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The binding an inlinable helper's definition introduced, recorded when that definition is
    // lowered. The registry is keyed by name, so a call names the helper only when its name resolves,
    // through the scopes in force, to this very binding: a pattern binder, a parameter or a local let
    // of the same name is another value (GRC_NO_INLINABLEDEFINITIONIDENTITY).
    private readonly Dictionary<string, TextSpan> _inlinableDefinitionSpans = new(StringComparer.Ordinal);

    private static bool InlinableDefinitionIdentityRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INLINABLEDEFINITIONIDENTITY") is null;

    private void RecordInlinableDefinition(string name)
    {
        if (Lookup(name)?.DefinitionSpan is { } span)
        {
            _inlinableDefinitionSpans[name] = span;
        }
    }

    // A name no scope binds (inside a copy lowered in an isolated scope) is the top-level helper.
    private bool InlinableNameResolvesToDefinition(string name)
        => !InlinableDefinitionIdentityRuleEnabled
            || !_inlinableDefinitionSpans.TryGetValue(name, out TextSpan definition)
            || Lookup(name) is not { } binding
            || binding.DefinitionSpan is { } span && span.Equals(definition);
}
