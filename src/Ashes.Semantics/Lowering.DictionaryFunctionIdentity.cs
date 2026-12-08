using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The binding a top-level capability dictionary function's definition introduced. The registry is
    // keyed by name and only a lambda parameter marks the name shadowed, so a call threads provider
    // dictionaries only when its name resolves, through the scopes in force, to this very binding: a
    // local let or a pattern binder of the same name is another function
    // (GRC_NO_DICTIONARYFUNCTIONIDENTITY).
    private readonly Dictionary<string, TextSpan> _dictionaryFunctionDefinitionSpans = new(StringComparer.Ordinal);

    private static bool DictionaryFunctionIdentityRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYFUNCTIONIDENTITY") is null;

    private void RecordDictionaryFunctionDefinition(string name)
    {
        if (_lambdaDepth == 0
            && _dictFunctions.ContainsKey(name)
            && Lookup(name)?.DefinitionSpan is { } span)
        {
            _dictionaryFunctionDefinitionSpans[name] = span;
        }
    }

    // A name no scope binds (a body lowered in an isolated scope) is the top-level function.
    private bool DictionaryFunctionNameResolvesToDefinition(string name)
        => !DictionaryFunctionIdentityRuleEnabled
            || !_dictionaryFunctionDefinitionSpans.TryGetValue(name, out TextSpan definition)
            || Lookup(name) is not { } binding
            || binding.DefinitionSpan is { } span && span.Equals(definition);
}
