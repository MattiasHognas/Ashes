using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A `let` binding a call the owner is handed keeps the owner's bytes alive behind the scope result
    // (LetBindsCallOfOwner), because a callee may hand an argument's bytes back. A callee only sees its
    // arguments' values, so an owner that reaches the call only through arguments of a type holding no
    // bytes at all (`fromInt(n + len(junk))`, an Int) cannot be viewed by its result. The argument
    // types are settled only once the body is lowered, after the owner's binding decided, so the
    // discovery pass records them per argument span and the emitting pass reads them
    // (GRC_NO_LETBOUNDVIEWARGUMENTTYPES). An argument the discovery pass did not settle, a callee
    // expression naming the owner, or a span lowered at differing types keeps the owner.
    private static bool LetBoundViewArgumentTypesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDVIEWARGUMENTTYPES") is null;

    // Discovery pass: the arguments through which an owner reaches a let-bound call.
    private readonly HashSet<Expr> _letBoundViewArguments = new(ReferenceEqualityComparer.Instance);

    private readonly List<(string Key, TypeRef Type)> _pendingLetBoundViewArgumentTypes = [];

    // Emitting pass: the argument spans every lowering in the discovery pass settled on a type
    // holding no bytes.
    private readonly HashSet<string> _bytelessLetBoundViewArguments = new(StringComparer.Ordinal);

    private string? LetBoundViewArgumentKey(Expr argument)
    {
        TextSpan span = AstSpans.GetOrDefault(argument);
        return span.Length == 0 || _derivedSpans.Contains(span) ? null : $"{span.Start}:{span.End}";
    }

    // Whether every argument of the call through which the owner reaches it was proven to hold no
    // bytes, and the callee expression does not name the owner.
    private bool CallReachesOwnerOnlyThroughBytelessArguments(Expr.Call call, string ownerName)
    {
        if (!LetBoundViewArgumentTypesEnabled)
        {
            return false;
        }

        bool proven = true;
        Expr current = call;
        while (current is Expr.Call application)
        {
            if (FreeVars(application.Arg, new HashSet<string>(StringComparer.Ordinal)).Contains(ownerName))
            {
                if (_collectInferredTraitElaboration)
                {
                    _letBoundViewArguments.Add(application.Arg);
                    proven = false;
                }
                else if (LetBoundViewArgumentKey(application.Arg) is not { } key
                    || !_bytelessLetBoundViewArguments.Contains(key))
                {
                    proven = false;
                }
            }

            current = application.Func;
        }

        return proven
            && !_collectInferredTraitElaboration
            && !FreeVars(current, new HashSet<string>(StringComparer.Ordinal)).Contains(ownerName);
    }

    // Discovery pass: owns nothing, so a binding that can carry text bytes walks its body as the
    // emitting pass's owner will, registering the arguments of the let-bound calls it reaches.
    private bool LetOwnershipSkippedInDiscovery(Expr.Let let, TypeRef valueType)
    {
        if (!_collectInferredTraitElaboration)
        {
            return false;
        }

        if (LetBoundViewArgumentTypesEnabled && TypeCarriesTextBytes(valueType, []))
        {
            _ = ResultMayViewCallArgument(let.Body, let.Name);
        }

        return true;
    }

    private void NoteLetBoundViewArgumentType(Expr expression, TypeRef type)
    {
        if (_letBoundViewArguments.Count > 0
            && _letBoundViewArguments.Contains(expression)
            && LetBoundViewArgumentKey(expression) is { } key)
        {
            _pendingLetBoundViewArgumentTypes.Add((key, type));
        }
    }

    private void CopyBytelessLetBoundViewArguments(Lowering discovery)
    {
        var carrying = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string key, TypeRef type) in discovery._pendingLetBoundViewArgumentTypes)
        {
            if (!discovery.TypeHoldsNoBytes(type))
            {
                carrying.Add(key);
            }
        }

        foreach ((string key, _) in discovery._pendingLetBoundViewArgumentTypes)
        {
            if (!carrying.Contains(key))
            {
                _bytelessLetBoundViewArguments.Add(key);
            }
        }
    }

    // Scalars, and tuples and lists of them: no string, bytes, closure or abstract part.
    private bool TypeHoldsNoBytes(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune => true,
            TypeRef.TTuple tuple => tuple.Elements.All(TypeHoldsNoBytes),
            TypeRef.TList list => TypeHoldsNoBytes(list.Element),
            _ => false,
        };
}
