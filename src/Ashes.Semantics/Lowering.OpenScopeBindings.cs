using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Ashes.Semantics;

// Which variables of a function's result a name in scope holds is asked for every function and
// every call of it, over every scope the function was created in, and each of those scopes names
// the whole program above it. A name bound to a closed scheme holds no variable and never will, so
// a scope is reduced once to the names that may: its other bindings, and those that stand for a
// function's own name. Scopes are immutable, so the reduced one stays right.
public sealed partial class Lowering
{
    private readonly ConditionalWeakTable<ImmutableSortedDictionary<string, Binding>, KeyValuePair<string, Binding>[]> _openScopeBindings = new();

    private KeyValuePair<string, Binding>[] OpenScopeBindings(ImmutableSortedDictionary<string, Binding> scope)
    {
        if (!_openScopeBindings.TryGetValue(scope, out KeyValuePair<string, Binding>[]? open))
        {
            open = [.. scope.Where(entry => !HoldsNoTypeVariableForGood(entry.Value))];
            _openScopeBindings.Add(scope, open);
        }

        return open;
    }

    private bool HoldsNoTypeVariableForGood(Binding binding)
        => SchemeOf(binding) is { } scheme
            && SchemeFreeVariables(scheme).Count == 0
            && !_letRecursiveSelfLocals.Contains(binding)
            && !_selfCaptureLabels.ContainsKey(binding);

    private static TypeScheme? SchemeOf(Binding binding)
        => binding switch
        {
            Binding.Scheme local => local.S,
            Binding.EnvScheme environment => environment.S,
            Binding.Intrinsic intrinsic => intrinsic.S,
            Binding.PreludeValue prelude => prelude.S,
            _ => null,
        };
}
