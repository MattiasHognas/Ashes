namespace Ashes.Semantics;

/// <summary>
/// A consumed argument the callee's result may reach is released spine-only after the call, so the
/// parts the result keeps stay alive. The reach comes from the callee's summary, which follows
/// values and not types: a walk over a list of instructions whose result is a list of integers read
/// out of them (`| Load(target, slot) -> collect(rest)(target :: loads)`) reaches the list, and its
/// constructor cells, each a part no value of the result's type can be, were left behind by the
/// spine-only release.
///
/// When the result's type can hold no heap part of the argument's type, the argument is released
/// with its parts. A result of unresolved type or a function value may hold anything and keeps the
/// spine-only release.
/// </summary>
public sealed partial class Lowering
{
    private static bool UnreachableArgumentPartsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNREACHABLEARGUMENTPARTS") is null;

    private void ReleaseConsumedArgumentsTheResultCannotHold(TypeRef resultType, List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!UnreachableArgumentPartsEnabled)
        {
            return;
        }

        for (int index = 0; index < consumedRuntimeArguments.Count; index++)
        {
            ConsumedRuntimeArgument argument = consumedRuntimeArguments[index];
            if (argument.PreserveEscapedChildren && !ResultMayHoldPartOf(resultType, argument.Type, new HashSet<string>(StringComparer.Ordinal)))
            {
                consumedRuntimeArguments[index] = argument with { PreserveEscapedChildren = false };
            }
        }
    }

    // Whether a result of `resultType` may hold the value or any heap part of a value of `valueType`:
    // the value's own type, its structural components and, once per type name, its constructors'
    // fields. Scalars are copied and hold nothing.
    private bool ResultMayHoldPartOf(TypeRef resultType, TypeRef valueType, HashSet<string> expandedTypeNames)
    {
        TypeRef pruned = Prune(valueType);
        if (CanArenaReset(pruned))
        {
            return false;
        }

        // A string or a byte buffer may be a view of the other's bytes.
        if (pruned is TypeRef.TStr or TypeRef.TBytes)
        {
            return CallResultMayContainArgumentType(resultType, new TypeRef.TStr(), new HashSet<string>(StringComparer.Ordinal))
                || CallResultMayContainArgumentType(resultType, new TypeRef.TBytes(), new HashSet<string>(StringComparer.Ordinal));
        }

        if (pruned is TypeRef.TVar or TypeRef.TTypeParam or TypeRef.TFun
            || pruned is TypeRef.TNamedType nonRegular && IsNonRegularRecursiveType(nonRegular)
            || CallResultMayContainArgumentType(resultType, pruned, new HashSet<string>(StringComparer.Ordinal)))
        {
            return true;
        }

        foreach (TypeRef component in StructuralComponentTypes(pruned))
        {
            if (ResultMayHoldPartOf(resultType, component, expandedTypeNames))
            {
                return true;
            }
        }

        if (pruned is not TypeRef.TNamedType named || !expandedTypeNames.Add(ExpandedInstanceName(named)))
        {
            return false;
        }

        return named.Symbol.Constructors.Any(constructor =>
            Enumerable.Range(0, constructor.Arity).Any(fieldIndex =>
                ResultMayHoldPartOf(resultType, InstantiatedFieldType(constructor, fieldIndex, named, instantiated: true), expandedTypeNames)));
    }
}
