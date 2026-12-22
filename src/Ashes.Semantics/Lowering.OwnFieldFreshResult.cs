using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The own-field record's shape for a fresh value (GRC_NO_OWNFIELDFRESHRESULT): a function whose
    // result type is not resolved in its own body (`Ok(reverse(acc))` while the error type is a
    // variable) builds the cell in the arena and hands the call's owned result to an owned slot,
    // which its return keeps because the result reaches it. The cell then holds a reference nothing
    // releases. A caller that matches on the call's result releases it at the end of the match, for
    // the constructors proven to own their fields: every leaf of the callee building one stores
    // only such kept values, or literals, in its heap fields, and every other leaf is a nullary
    // constructor, another constructor's cell, or the callee's own tail call. The match's result
    // must not be able to hold the field or any part of it.
    private static bool OwnFieldFreshResultRuleEnabled =>
        OwnFieldRecordRuleEnabled && Environment.GetEnvironmentVariable("GRC_NO_OWNFIELDFRESHRESULT") is null;

    // The constructor argument whose fresh value an owned slot holds, and per function label the
    // ones whose slot the function's return left unreleased behind its result.
    private readonly Dictionary<GeneralRcOwnedSlot, Expr> _freshFieldSlotArguments = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, HashSet<Expr>> _keptFreshFieldArguments = new(StringComparer.Ordinal);

    private void NoteFreshFieldOwnedSlot(GeneralRcOwnedSlot owned, Expr argument)
    {
        if (OwnFieldFreshResultRuleEnabled)
        {
            _freshFieldSlotArguments[owned] = argument;
        }
    }

    private void NoteKeptFreshFieldSlots(string label, List<GeneralRcOwnedSlot> releasable)
    {
        if (!OwnFieldFreshResultRuleEnabled || _freshFieldSlotArguments.Count == 0)
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots)
        {
            if (owned.Predecessor
                || owned.HandedOverParts
                || releasable.Contains(owned)
                || _ownedSlotSources.ContainsKey(owned)
                || !_freshFieldSlotArguments.TryGetValue(owned, out Expr? argument))
            {
                continue;
            }

            if (!_keptFreshFieldArguments.TryGetValue(label, out HashSet<Expr>? kept))
            {
                kept = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
                _keptFreshFieldArguments[label] = kept;
            }

            kept.Add(argument);
        }
    }

    // The heap types a value of this type is made of: the type itself and everything below it.
    private void CollectHeapPartTypes(TypeRef type, List<TypeRef> parts, HashSet<string> seen)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned) || !seen.Add(Pretty(pruned)))
        {
            return;
        }

        parts.Add(pruned);
        switch (pruned)
        {
            case TypeRef.TList list:
                CollectHeapPartTypes(list.Element, parts, seen);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    CollectHeapPartTypes(element, parts, seen);
                }

                break;
            case TypeRef.TNamedType named when IsNonRegularRecursiveType(named):
                // Each step of a non-regular type instantiates a larger one, so the walk would never
                // close: the type is left as a part no release by type reaches.
                break;
            case TypeRef.TNamedType named:
                foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
                {
                    for (int index = 0; index < constructor.Arity; index++)
                    {
                        CollectHeapPartTypes(InstantiateConstructorParameterType(constructor, index, named), parts, seen);
                    }
                }

                break;
            default:
                break;
        }
    }

    // The constructors of a match's scrutinee type whose heap fields the match's result cannot hold,
    // whole or in part.
    private HashSet<ConstructorSymbol> ConstructorsOutOfMatchResultReach(TypeRef.TNamedType named, TypeRef matchType)
    {
        HashSet<ConstructorSymbol> clear = new(ReferenceEqualityComparer.Instance);
        if (!OwnFieldFreshResultRuleEnabled)
        {
            return clear;
        }

        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            List<TypeRef> parts = [];
            HashSet<string> seen = new(StringComparer.Ordinal);
            for (int index = 0; index < constructor.Arity; index++)
            {
                CollectHeapPartTypes(InstantiateConstructorParameterType(constructor, index, named), parts, seen);
            }

            if (parts.Count > 0 && parts.All(part => IsReleasableFieldPart(part) && !ContainsResolvedType(matchType, part, [])))
            {
                clear.Add(constructor);
            }
        }

        return clear;
    }

    private bool IsReleasableFieldPart(TypeRef part)
        => part is TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt or TypeRef.TList or TypeRef.TTuple
            || (part is TypeRef.TNamedType named
                && named.Symbol.Constructors.Count > 0
                && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && !string.Equals(named.Symbol.Name, "Task", StringComparison.Ordinal)
                && !IsNonRegularRecursiveType(named)
                && !ContainsUnresolvedLayoutType(named, []));

    // The constructors a settling match may release the fields of: proven to own them in the callee,
    // and out of the match result's reach.
    private HashSet<ConstructorSymbol>? FreshFieldOwningConstructors(PendingTakenOverSettle settle)
    {
        if (!OwnFieldFreshResultRuleEnabled
            || settle.MatchSiteConstructors is not { Count: > 0 } site
            || settle.Callee is not { } key
            || !_maFuncs.TryGetValue(key, out (List<string> Params, Expr Body) info)
            || !_maKeyName.TryGetValue(key, out string? selfName)
            || info.Params.Contains(selfName, StringComparer.Ordinal))
        {
            return null;
        }

        HashSet<Expr> kept = new(ReferenceEqualityComparer.Instance);
        foreach (string label in ReturnedClosureChain(settle.Label))
        {
            if (_keptFreshFieldArguments.TryGetValue(label, out HashSet<Expr>? arguments))
            {
                kept.UnionWith(arguments);
            }
        }

        HashSet<ConstructorSymbol> owning = new(ReferenceEqualityComparer.Instance);
        HashSet<ConstructorSymbol> other = new(ReferenceEqualityComparer.Instance);
        if (kept.Count == 0 || !FreshFieldLeaves(info.Body, selfName, info.Params.Count, kept, owning, other))
        {
            return null;
        }

        owning.ExceptWith(other);
        owning.IntersectWith(site);
        return owning;
    }

    // Sorts the constructor of every leaf into the ones whose cell owns its heap fields and the
    // others; false when a leaf is anything but a constructor's cell or the function's own tail call.
    private bool FreshFieldLeaves(Expr expression, string selfName, int arity, HashSet<Expr> kept, HashSet<ConstructorSymbol> owning, HashSet<ConstructorSymbol> other)
    {
        switch (expression)
        {
            case Expr.If iff:
                return FreshFieldLeaves(iff.Then, selfName, arity, kept, owning, other)
                    && FreshFieldLeaves(iff.Else, selfName, arity, kept, owning, other);
            case Expr.Match match:
                return match.Cases.All(arm => !PatternBinderNames(arm.Pattern).Contains(selfName)
                    && FreshFieldLeaves(arm.Body, selfName, arity, kept, owning, other));
            case Expr.Let let:
                return !string.Equals(let.Name, selfName, StringComparison.Ordinal)
                    && FreshFieldLeaves(let.Body, selfName, arity, kept, owning, other);
            case Expr.Var variable:
                return _constructorSymbols.TryGetValue(variable.Name, out ConstructorSymbol? nullary) && nullary.Arity == 0;
            case Expr.Call call:
                {
                    List<Expr> arguments = CallArguments(call, out Expr root);
                    if (root is not Expr.Var callee)
                    {
                        return false;
                    }

                    if (string.Equals(callee.Name, selfName, StringComparison.Ordinal))
                    {
                        return arguments.Count == arity;
                    }

                    if (!_constructorSymbols.TryGetValue(callee.Name, out ConstructorSymbol? constructor) || constructor.Arity != arguments.Count)
                    {
                        return false;
                    }

                    bool owns = arguments.Exists(kept.Contains)
                        && arguments.TrueForAll(argument => kept.Contains(argument) || argument is Expr.IntLit or Expr.BoolLit or Expr.StrLit);
                    (owns ? owning : other).Add(constructor);
                    return true;
                }
            default:
                return false;
        }
    }
}
