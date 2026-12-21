using Ashes.Frontend;

namespace Ashes.Semantics;

// The reuse-specialization registry is keyed by a top-level function's name, so a local let, a
// parameter or a pattern binder of the same name in force at a call is another value: a call through
// it must not be lowered as a copy of the top-level function's body, which would type-check that body
// at the local's types. A flat top-level declaration records the span of its name, and a lookup only
// answers where the name resolves to the binding that declaration introduced. The entry body's
// let-chain registers only names bound once in the whole body, so it needs no such check
// (GRC_NO_SPECIALIZABLEIDENTITY).
public sealed partial class Lowering
{
    private readonly Dictionary<string, TextSpan> _specializableFunctionDefinitions = new(StringComparer.Ordinal);

    private static bool SpecializableIdentityEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SPECIALIZABLEIDENTITY") is null;

    private void RecordSpecializableDefinition(string name, TextSpan definition)
    {
        if (definition.Length > 0)
        {
            _specializableFunctionDefinitions[name] = definition;
        }
    }

    // The registered reuse specialization of the function the name resolves to in the scopes in force.
    private bool TryGetSpecializableFunction(string name, out (Expr.Lambda Lambda, string LinearParam, int ArgCount) specialization)
        => _specializableFunctions.TryGetValue(name, out specialization)
            && (!SpecializableIdentityEnabled
                || !_specializableFunctionDefinitions.TryGetValue(name, out TextSpan definition)
                || BindingIsDefinition(Lookup(name), definition));
}
