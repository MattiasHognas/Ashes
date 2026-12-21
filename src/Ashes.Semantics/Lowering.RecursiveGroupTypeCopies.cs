using System.Collections.Immutable;
using System.Text;
using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// Type copies of mutually recursive groups. A generic member of a <c>let recursive ... and ...</c>
/// group has the same problem as a generic single function (a result whose layout holds a type
/// variable cannot be normalized by the shared body), but its body reaches its siblings by symbol,
/// so a copy of one member alone would still call the generic siblings. A call from outside the group
/// that fixes a member's parameter types routes to that member's copy within a copy of the whole
/// group: every member is instantiated jointly from the generalized schemes, the called member's
/// parameters are pinned to the call's types, and the copies are lowered against the original shared
/// environment layout with the siblings bound to one another's copies (`GRC_NO_GROUPTYPECOPIES`).
/// A group lowered as a mutual tail-call dispatch loop keeps the shared body: a copy without that
/// loop would grow the stack where the original does not.
/// </summary>
public sealed partial class Lowering
{
    private static bool RecursiveGroupTypeCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_GROUPTYPECOPIES") is null;

    private sealed record RecursiveGroupCopySource(
        RecursiveGroupExpr Group,
        IReadOnlyList<Expr.Lambda> Lambdas,
        IReadOnlyList<string> Labels,
        IReadOnlyList<TypeScheme> Schemes,
        IReadOnlyList<string> SharedCaptures);

    // Copies of whole groups, keyed by the group and the joint instantiation of every member: the
    // member labels, or null for a copy that did not lower cleanly.
    private readonly Dictionary<string, string[]?> _recursiveGroupCopies = new(StringComparer.Ordinal);

    private readonly Dictionary<RecursiveGroupExpr, int> _recursiveGroupCopyIds = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Registers every generic member of a just-lowered top-level group whose result layout holds a
    /// parameter's type variable, or that left a type copy call unrouted at its own variables, as a
    /// type copy candidate of the whole group. The continuation scope is already pushed, so each
    /// member's name resolves to the binding a call must name for the copy to apply.
    /// </summary>
    private void TryRegisterRecursiveGroupTypeCopies(
        RecursiveGroupExpr group,
        IReadOnlyList<(string Name, Expr Value)> bindings,
        RecursiveGroupSetup setup,
        TypeScheme[] schemes,
        bool closureLowered,
        int unroutedTypeCopyCallsBefore)
    {
        if (!RecursiveGroupTypeCopiesEnabled
            || !closureLowered
            || !_configuration.EnableElementSpecialization
            || _lambdaDepth != 0
            || _elementSpecializationDepth != 0
            || !GroupAdmitsTypeCopies(bindings, schemes, out List<Expr.Lambda> lambdas))
        {
            return;
        }

        var source = new RecursiveGroupCopySource(group, lambdas, setup.Labels, schemes, setup.Context.SharedCaptures);
        ImmutableSortedDictionary<string, Binding>[] definitionScopes = _scopes.ToArray();
        for (int index = 0; index < bindings.Count; index++)
        {
            string name = bindings[index].Name;
            int arity = CountLambdaChain(lambdas[index]);
            TypeScheme scheme = schemes[index];
            if (scheme.Quantified.Count == 0
                || (!HasUnresolvedResultLayout(scheme.Body, arity)
                    && !SettlesUnroutedTypeCopyCalls(scheme.Body, arity, unroutedTypeCopyCallsBefore))
                || !TryResolveKnownFunctionLabel(name, out string label)
                || !string.Equals(label, setup.Labels[index], StringComparison.Ordinal))
            {
                continue;
            }

            _elementSpecializationCandidates[name] = new ElementSpecializationCandidate(name, label, group, lambdas[index], arity)
            {
                TypeCopy = true,
                Captures = source.SharedCaptures,
                DefinitionScopes = source.SharedCaptures.Count == 0 ? null : definitionScopes,
                DefinitionKnownLabels = _knownFunctionLabelsBySlot,
                Scheme = scheme,
                Group = source,
                GroupMember = index,
            };
        }
    }

    // Every member is an unconstrained function needing no capability and no trait dictionary: a copy
    // is lowered in an isolated scope, where neither evidence nor a provider in scope at a call exists.
    private bool GroupAdmitsTypeCopies(
        IReadOnlyList<(string Name, Expr Value)> bindings,
        TypeScheme[] schemes,
        out List<Expr.Lambda> lambdas)
    {
        lambdas = [];
        for (int index = 0; index < bindings.Count; index++)
        {
            (string name, Expr value) = bindings[index];
            if (value is not Expr.Lambda lambda
                || schemes[index].Constraints.Count > 0
                || _traitDictionaryFunctions.ContainsKey(name)
                || _dictFunctions.ContainsKey(name)
                || ArrowNeedsCapability(schemes[index].Body))
            {
                return false;
            }

            lambdas.Add(lambda);
        }

        return true;
    }

    /// <summary>
    /// The label of the called member's copy within the group copy at the call's types, lowering the
    /// group copy on first use. Members are instantiated with one substitution, so a variable two
    /// members share in their schemes is the same variable in the copy; pinning the called member's
    /// parameters settles every member that shares them.
    /// </summary>
    private string? GetOrCreateRecursiveGroupCopy(
        ElementSpecializationCandidate candidate,
        RecursiveGroupCopySource source,
        IReadOnlyList<TypeRef> parameterTypes)
    {
        int diagnosticsBefore = _diag.StructuredErrors.Count;
        TypeRef[] memberTypes = InstantiateGroupJointly(source.Schemes);
        TypeRef stage = memberTypes[candidate.GroupMember];
        foreach (TypeRef parameterType in FreshenTypeVariables(parameterTypes))
        {
            if (Prune(stage) is not TypeRef.TFun function)
            {
                return null;
            }

            Unify(function.Arg, parameterType);
            stage = function.Ret;
        }

        if (_diag.StructuredErrors.Count > diagnosticsBefore)
        {
            _diag.TruncateTo(diagnosticsBefore);
            return null;
        }

        string cacheKey = GroupCopyKey(source.Group, memberTypes);
        if (_recursiveGroupCopies.TryGetValue(cacheKey, out string[]? cached))
        {
            return cached?[candidate.GroupMember];
        }

        if (Environment.GetEnvironmentVariable("ASHES_COUNT_COPIES") is not null)
        {
            Console.Error.WriteLine($"ASHES_COPY group {candidate.Name} depth={_elementSpecializationDepth}");
        }

        string[] labels = new string[source.Labels.Count];
        for (int index = 0; index < labels.Length; index++)
        {
            labels[index] = $"{source.Labels[index]}__group${_recursiveGroupCopies.Count}";
            _functionNameByLabel[labels[index]] = source.Group.Bindings[index].Name;
            RegisterOwnershipFunctionLabel(labels[index], GetRecursiveGroupMemberKey(source.Group, index));
        }

        _recursiveGroupCopies[cacheKey] = labels;
        if (!LowerRecursiveGroupCopy(candidate, source, memberTypes, labels, cacheKey))
        {
            _recursiveGroupCopies[cacheKey] = null;
            return null;
        }

        return labels[candidate.GroupMember];
    }

    private TypeRef[] InstantiateGroupJointly(IReadOnlyList<TypeScheme> schemes)
    {
        var substitution = new Dictionary<int, TypeRef>();
        foreach (TypeScheme scheme in schemes)
        {
            foreach (TypeVar variable in scheme.Quantified)
            {
                if (!substitution.ContainsKey(variable.Id))
                {
                    substitution[variable.Id] = NewTypeVar();
                }
            }
        }

        return schemes.Select(scheme => ApplyInstSubst(scheme.Body, substitution)).ToArray();
    }

    // The group's identity and every member's type, with the variables still free numbered in order of
    // appearance: two calls settling the same instantiation share one copy.
    private string GroupCopyKey(RecursiveGroupExpr group, TypeRef[] memberTypes)
    {
        if (!_recursiveGroupCopyIds.TryGetValue(group, out int id))
        {
            id = _recursiveGroupCopyIds.Count;
            _recursiveGroupCopyIds[group] = id;
        }

        var key = new StringBuilder($"group#{id}");
        var variables = new Dictionary<int, int>();
        foreach (TypeRef type in memberTypes)
        {
            key.Append('|').Append(GroupCopyTypeKey(type, variables));
        }

        return key.ToString();
    }

    private string GroupCopyTypeKey(TypeRef type, Dictionary<int, int> variables)
    {
        return Prune(type) switch
        {
            TypeRef.TList list => $"List({GroupCopyTypeKey(list.Element, variables)})",
            TypeRef.TTuple tuple => $"Tuple({string.Join(",", tuple.Elements.Select(element => GroupCopyTypeKey(element, variables)))})",
            TypeRef.TFun function => $"Fun({GroupCopyTypeKey(function.Arg, variables)},{GroupCopyTypeKey(function.Ret, variables)})",
            TypeRef.TPtr pointer => $"Ptr({GroupCopyTypeKey(pointer.Pointee, variables)})",
            TypeRef.TNamedType named =>
                $"Named#{ElementSpecializationSymbolId(named.Symbol)}({string.Join(",", named.TypeArgs.Select(argument => GroupCopyTypeKey(argument, variables)))})",
            TypeRef.TVar variable => $"V{OrdinalOf(variable.Id, variables)}",
            TypeRef other => ElementSpecializationTypeKey(other),
        };
    }

    private static int OrdinalOf(int variable, Dictionary<int, int> variables)
    {
        if (!variables.TryGetValue(variable, out int ordinal))
        {
            ordinal = variables.Count;
            variables[variable] = ordinal;
        }

        return ordinal;
    }

    private bool LowerRecursiveGroupCopy(
        ElementSpecializationCandidate candidate,
        RecursiveGroupCopySource source,
        TypeRef[] memberTypes,
        string[] labels,
        string cacheKey)
    {
        int diagnosticsBefore = _diag.StructuredErrors.Count;
        ElementSpecializationSavedContext saved = EnterElementSpecializationContext([]);
        EnterTypeCopyScope(candidate, labels[candidate.GroupMember], cacheKey);
        _forcedCopyCaptures = null;
        try
        {
            RecursiveGroupContext context = CreateRecursiveGroupCopyContext(source, memberTypes, labels);
            for (int index = 0; index < labels.Length; index++)
            {
                Expr.Lambda lambda = source.Lambdas[index];
                _specializationConcreteParamTypes = CollectAppliedParameterTypes(memberTypes[index], CountLambdaChain(lambda));
                _specializationParamCursor = 0;
                (_, TypeRef closureType) = LowerLambdaCore(
                    lambda,
                    selfName: null,
                    selfType: null,
                    stackAllocateClosure: false,
                    recursiveGroup: context,
                    forcedLabel: labels[index],
                    originSeed: CreateSpecializationOriginSeed(
                        IrFunctionOriginKind.ElementSpecialization,
                        lambda,
                        source.Group.Bindings[index].Name,
                        cacheKey + "#" + index));
                Unify(memberTypes[index], closureType);
            }

            if (_diag.StructuredErrors.Count > diagnosticsBefore)
            {
                _diag.TruncateTo(diagnosticsBefore);
                return false;
            }

            return true;
        }
        finally
        {
            _forcedCopyCaptures = null;
            LeaveTypeCopyPinScope(cacheKey);
            _definitionScopeKnownLabels = null;
            LeaveElementSpecializationContext(saved);
        }
    }

    // The copy's members, bound to one another by their copy labels and jointly instantiated types,
    // over the original group's shared environment layout. The environment temp only feeds the
    // incidental closures the copy's lowering leaves behind, which are discarded.
    private RecursiveGroupContext CreateRecursiveGroupCopyContext(
        RecursiveGroupCopySource source,
        TypeRef[] memberTypes,
        string[] labels)
    {
        var members = new RecursiveGroupMember[labels.Length];
        for (int index = 0; index < labels.Length; index++)
        {
            _forcedCaptureLabels.Add(labels[index]);
            members[index] = new RecursiveGroupMember(
                source.Group.Bindings[index].Name,
                labels[index],
                memberTypes[index],
                GetSpan(source.Group.Bindings[index].Value),
                []);
        }

        int environmentTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(environmentTemp, 0));
        return new RecursiveGroupContext
        {
            SharedCaptures = source.SharedCaptures,
            SharedEnvPtrTemp = environmentTemp,
            Members = members,
            DefinitionScopeLabels = true,
        };
    }
}
