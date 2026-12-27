using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure escaping the scope of a counted `let` it captures is reference-counted, and its caller
// reclaims the arena behind the call, since such a result needs nothing of it. A capture with no
// owner in the function (a parameter, a name matched out of one) was stored bare all the same:
// `wrap(g) = let ys = build(2)([]) in given (k) -> g.text + k + joinAll("")(ys)` kept a pointer to
// the record its caller had built in the arena just reclaimed. The environment now holds a reference
// of its own to each such value, a retain of a counted one and a counted copy of an arena one,
// released by the closure's dropper. A closure capturing a value counted data cannot own (a closure
// of a declined type, a type not resolved yet) stays in the arena, where the caller keeps the window.
// Which captures the closure owns is decided once, before its environment is filled, and handed on
// with the request: the dropper is made after the body is lowered, when more types may be known
// (GRC_NO_ESCAPINGCLOSUREUNOWNEDCAPTURE).
public sealed partial class Lowering
{
    private static bool EscapingClosureUnownedCaptureEnabled
        => RuleSwitches.ESCAPINGCLOSUREUNOWNEDCAPTURE;

    private readonly Dictionary<Expr.Lambda, IReadOnlySet<string>> _escapingClosureOwnedCaptures = new(ReferenceEqualityComparer.Instance);

    // Whether every capture of an escaping closure that no owner of the function covers can be owned
    // by its environment; the ones that need it are noted.
    private bool EscapingClosureCanOwnUnownedCaptures(Expr.Lambda lambda, IEnumerable<string> captures)
    {
        if (!EscapingClosureUnownedCaptureEnabled)
        {
            return true;
        }

        HashSet<string> owned = new(StringComparer.Ordinal);
        foreach (string capture in captures)
        {
            if (!IsUnownedHeapCapture(capture, out TypeRef type))
            {
                continue;
            }

            if (!CanOwnEscapingCapture(type))
            {
                _escapingClosureOwnedCaptures.Remove(lambda);
                return false;
            }

            owned.Add(capture);
        }

        _escapingClosureOwnedCaptures[lambda] = owned;
        return true;
    }

    // A top-level function, a trait dictionary and a method read from one live as long as the program
    // or are owned by rules of their own; a string parameter normalized at entry is moved.
    private bool IsUnownedHeapCapture(string capture, out TypeRef type)
    {
        type = Lookup(capture) is { } binding ? Prune(binding.Type) : new TypeRef.TInt();
        return LookupOwnedValue(capture) is null
            && Lookup(capture) is Binding.Local or Binding.Env or Binding.Scheme or Binding.EnvScheme
            && !CanArenaReset(type)
            && !IsTopLevelFunctionCapture(capture)
            && !capture.StartsWith("__trait_", StringComparison.Ordinal)
            && !_traitDictionaryParameterMetadata.ContainsKey(capture)
            && !_borrowedTraitDictionaryBindings.Contains(capture)
            && !_selectedTraitMethodBindings.Contains(capture)
            && !IsNormalizedAlwaysReturnedStringParameterRead(new Expr.Var(capture));
    }

    private bool CanOwnEscapingCapture(TypeRef type)
        => !ContainsUnresolvedLayoutType(type, [])
            && (type is TypeRef.TFun function ? IsClosureDataAdmissible(function) : CanRuntimeNormalizeClosureCapture(type));

    // A function capture with no owner of its own — a loop's adopted argument the frame releases at
    // the back edge while a wrapper built from it survives — is taken over by the environment as a
    // guarded retain: a counted one keeps a reference of its own, released by the dropper, and an
    // arena one is stored as it was. Only a capture typed as a function is taken: the retain and the
    // dropper ask the word whether it lies in the counted region, and a capture of an unresolved
    // type may hold a scalar or a resource handle whose value lies there without being a cell.
    // Null when the takeover rule is off, the capture has an owner of its own,
    // the request emits no counted closure, or the environment was already decided to own the
    // capture: that one is retained or copied onto the counted heap, never stored as it was, since
    // an arena closure the counted one outlives is reclaimed under it.
    private TypeRef? UnownedFunctionCaptureType(string capture, LoweredValueRequest request)
        => EscapingClosureUnownedCaptureEnabled
            && request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && request.ClosureOwnedCaptures?.Contains(capture) != true
            && IsUnownedHeapCapture(capture, out TypeRef type)
            && Prune(type) is TypeRef.TFun
                ? Prune(type)
                : null;

    private LoweredValueRequest WithEscapingOwnedCaptures(Expr.Lambda lambda, LoweredValueRequest request)
        => request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && _escapingClosureOwnedCaptures.TryGetValue(lambda, out IReadOnlySet<string>? owned)
                ? request with { ClosureOwnedCaptures = owned }
                : request;

    private TypeRef? EscapingClosureOwnedCaptureType(string capture, LoweredValueRequest request)
        => request.ClosureOwnedCaptures?.Contains(capture) == true && Lookup(capture) is { } binding
            ? Prune(binding.Type)
            : null;
}
