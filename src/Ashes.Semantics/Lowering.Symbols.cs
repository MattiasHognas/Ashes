using System.Diagnostics;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    /// <summary>
    /// Resolves a user-written <see cref="TypeExpr"/> to its internal <see cref="TypeRef"/>.
    /// Unknown types produce a diagnostic and return <see cref="TypeRef.TNever"/>.
    /// </summary>
    private TypeRef ResolveTypeExpr(TypeExpr typeExpr)
    {
        return typeExpr switch
        {
            TypeExpr.UnitType => _resolvedTypes["Unit"],
            TypeExpr.Named { Name: "Int" } => new TypeRef.TInt(),
            TypeExpr.Named { Name: "Bool" } => new TypeRef.TBool(),
            TypeExpr.Named { Name: "Str" } => new TypeRef.TStr(),
            TypeExpr.Named { Name: "Rune" } => new TypeRef.TRune(),
            TypeExpr.Named { Name: "Float" } => new TypeRef.TFloat(),
            TypeExpr.Named { Name: "BigInt" } => new TypeRef.TBigInt(),
            TypeExpr.Named n when _typeExprParamScope?.TryGetValue(n.Name, out var scoped) == true => scoped,
            TypeExpr.Named n => ResolveTypeName(n.Name),
            TypeExpr.Applied a => ResolveTypeName(a.Name, a.Args.Select(ResolveTypeExpr).ToList()),
            TypeExpr.Arrow arr => new TypeRef.TFun(ResolveTypeExpr(arr.From), ResolveTypeExpr(arr.To))
            {
                Row = arr.Needs is null ? null : ResolveNeedsRow(arr.Needs)
            },
            TypeExpr.TupleType t when t.Elements.Count == 0 => _resolvedTypes["Unit"],
            TypeExpr.TupleType t => new TypeRef.TTuple(t.Elements.Select(ResolveTypeExpr).ToList()),
            _ => throw new NotSupportedException($"Unknown TypeExpr: {typeExpr.GetType().Name}")
        };
    }

    /// <summary>
    /// Lowers a record literal expression:
    /// <c>TypeName { field1 = e1, field2 = e2 }</c>.
    /// Field values are reordered to match the declared field order.
    /// </summary>
    private (int, TypeRef) LowerRecordLit(Expr.RecordLit recordLit, LoweredValueRequest request)
    {
        if (!TryResolveConstructorSymbol(recordLit.TypeName, GetSpan(recordLit), out var ctor))
        {
            if (!_typeSymbols.TryGetValue(recordLit.TypeName, out var typeSym))
            {
                ReportDiagnostic(GetSpan(recordLit), $"Unknown record type '{recordLit.TypeName}'.");
                return ReturnNeverWithDummyTemp();
            }

            // Type exists but no matching constructor — not a record type
            ReportDiagnostic(GetSpan(recordLit), $"Type '{recordLit.TypeName}' is not a record type.");
            return ReturnNeverWithDummyTemp();
        }

        var fieldNames = ctor.DeclaringSyntax.FieldNames;
        if (fieldNames.Count == 0)
        {
            ReportDiagnostic(GetSpan(recordLit), $"Type '{recordLit.TypeName}' is not a record type.");
            return ReturnNeverWithDummyTemp();
        }

        if (recordLit.Fields.Count == 0 && ctor.Arity > 0)
        {
            ReportDiagnostic(GetSpan(recordLit), $"Record literal for '{recordLit.TypeName}' must provide all {ctor.Arity} field(s).");
            return ReturnNeverWithDummyTemp();
        }

        // Validate that all provided fields exist, and that all required fields are present
        var providedByName = new Dictionary<string, Expr>(StringComparer.Ordinal);
        foreach (var (name, value) in recordLit.Fields)
        {
            if (!fieldNames.Contains(name, StringComparer.Ordinal))
            {
                ReportDiagnostic(GetSpan(recordLit), $"Record type '{recordLit.TypeName}' has no field '{name}'.");
            }
            else if (providedByName.ContainsKey(name))
            {
                ReportDiagnostic(GetSpan(recordLit), $"Field '{name}' is provided more than once in record literal for '{recordLit.TypeName}'.");
            }
            else
            {
                providedByName[name] = value;
            }
        }

        foreach (var fn in fieldNames)
        {
            if (!providedByName.ContainsKey(fn))
            {
                ReportDiagnostic(GetSpan(recordLit), $"Missing field '{fn}' in record literal for '{recordLit.TypeName}'.");
                return ReturnNeverWithDummyTemp();
            }
        }

        return LowerRecordConstructor(
            recordLit,
            ctor,
            fieldNames,
            providedByName,
            request);
    }

    private (int Temp, TypeRef Type) LowerRecordConstructor(
        Expr.RecordLit recordLit,
        ConstructorSymbol constructor,
        IReadOnlyList<string> fieldNames,
        IReadOnlyDictionary<string, Expr> fields,
        LoweredValueRequest request) =>
        LowerConstructorApplication(
            constructor,
            fieldNames.Select(fieldName => fields[fieldName]).ToList(),
            location: ResolveSourceLocation(AstSpans.GetOrDefault(recordLit)),
            request: request,
            written: recordLit);

    /// <summary>
    /// Lowers a record update expression:
    /// <c>{ target with field1 = e1, field2 = e2 }</c>.
    /// Produces a fresh ADT with unchanged fields copied and specified fields replaced.
    /// </summary>
    private (int, TypeRef) LowerRecordUpdate(
        Expr.RecordUpdate recordUpdate,
        LoweredValueRequest request)
    {
        var (targetTemp, targetType) = LowerExpr(recordUpdate.Target);
        var prunedTarget = Prune(targetType);

        if (prunedTarget is not TypeRef.TNamedType namedType)
        {
            ReportDiagnostic(GetSpan(recordUpdate), $"Record update requires a record type, got {Pretty(prunedTarget)}.");
            return ReturnNeverWithDummyTemp();
        }

        var typeSymbol = namedType.Symbol;
        if (typeSymbol.Constructors.Count != 1 || typeSymbol.Constructors[0].DeclaringSyntax.FieldNames.Count == 0)
        {
            ReportDiagnostic(GetSpan(recordUpdate), $"Type '{typeSymbol.Name}' is not a record type and cannot be updated with '{{ with }}'.");
            return ReturnNeverWithDummyTemp();
        }

        var ctor = typeSymbol.Constructors[0];
        var fieldNames = ctor.DeclaringSyntax.FieldNames;

        // Validate update fields
        var updateByName = new Dictionary<string, Expr>(StringComparer.Ordinal);
        foreach (var (name, value) in recordUpdate.Updates)
        {
            if (!fieldNames.Contains(name, StringComparer.Ordinal))
            {
                ReportDiagnostic(GetSpan(recordUpdate), $"Record type '{typeSymbol.Name}' has no field '{name}'.");
                return ReturnNeverWithDummyTemp();
            }

            if (updateByName.ContainsKey(name))
            {
                ReportDiagnostic(GetSpan(recordUpdate), $"Field '{name}' is updated more than once in record update for '{typeSymbol.Name}'.");
            }
            else
            {
                updateByName[name] = value;
            }
        }

        var resultType = namedType;
        int tag = GetConstructorTag(ctor);

        // Load all field values, then store update values, allocate new cell
        Binding.Local? targetParameter = TryResolveTcoParameterRead(recordUpdate.Target, prunedTarget, out _);
        var fieldTemps = BuildRecordUpdateFieldTemps(ctor, fieldNames, updateByName, targetTemp, targetParameter, resultType, request);

        int ptrTemp = NewTemp();
        bool tagless = IsTaglessConstructor(ctor);
        Emit(new IrInst.AllocAdt(ptrTemp, tag, ctor.Arity, Tagless: tagless));
        _ = _recordUpdateCells.Add(_inst[^1]);
        for (int i = 0; i < fieldTemps.Length; i++)
        {
            Emit(new IrInst.SetAdtField(ptrTemp, i, fieldTemps[i], tagless));
        }

        return (ptrTemp, resultType);
    }

    /// <summary>
    /// Builds the per-field temps for a record update: updated fields are lowered and unified with
    /// their declared parameter types; unchanged fields are loaded from the update target.
    /// An updated field is a constructor argument of the rebuilt cell, so it takes the request the
    /// constructor path hands its arguments (an arena cell, hence no runtime-managed parent) and the
    /// same escaping-child retain: a runtime-managed value stored into the new cell — a list literal
    /// over a borrowed RC record, a `let`-bound call result — keeps a reference of its own past the
    /// scope that owns it, instead of dangling once that scope's release fires.
    /// </summary>
    private int[] BuildRecordUpdateFieldTemps(
        ConstructorSymbol ctor,
        IReadOnlyList<string> fieldNames,
        Dictionary<string, Expr> updateByName,
        int targetTemp,
        Binding.Local? targetParameter,
        TypeRef.TNamedType resultType,
        LoweredValueRequest request)
    {
        LoweredValueRequest childRequest = request with
        {
            RuntimeRepresentation = request.RuntimeRepresentation
                & ~(LoweredValueRuntimeRepresentation.Adt | LoweredValueRuntimeRepresentation.Record),
        };
        var fieldTemps = new int[fieldNames.Count];
        for (int i = 0; i < fieldNames.Count; i++)
        {
            if (updateByName.TryGetValue(fieldNames[i], out var updateExpr))
            {
                TypeRef paramType = Prune(InstantiateConstructorParameterType(ctor, i, resultType));
                HandOverChosenResource(updateExpr);
                (int updateTemp, TypeRef updateType) = LowerRuntimeManagedConstructorArgument(
                    updateExpr,
                    paramType,
                    runtimeManagedParent: false,
                    childRequest);
                updateTemp = RetainEscapingConstructorArgument(
                    updateExpr,
                    updateTemp,
                    updateType,
                    runtimeManagedCandidate: false,
                    request);
                Unify(paramType, updateType);
                HandFreshRecordUpdateChildToOwnedSlot(updateExpr, updateTemp, paramType, resultType);
                fieldTemps[i] = updateTemp;
                MarkResourceStored(updateExpr);
            }
            else
            {
                int loadedTemp = NewTemp();
                Emit(new IrInst.GetAdtField(loadedTemp, targetTemp, i, IsTaglessConstructor(ctor)));
                fieldTemps[i] = RetainUnchangedRecordUpdateField(
                    targetParameter,
                    loadedTemp,
                    InstantiateConstructorParameterType(ctor, i, resultType),
                    resultType);
            }
        }

        return fieldTemps;
    }

    private void RegisterTypeDeclarations(
        IReadOnlyList<TypeDecl> typeDecls,
        IReadOnlyList<TypeAliasDecl> typeAliasDecls,
        IReadOnlyList<ZeroCostTypeDecl> zeroCostTypeDecls)
    {
        // Every name that denotes a concrete type — builtins registered already, all user types in
        // this program (so forward references resolve), and the primitives. A constructor field that
        // names something outside this set is an implicit type parameter.
        var knownTypeNames = new HashSet<string>(_typeSymbols.Keys, StringComparer.Ordinal);
        knownTypeNames.UnionWith(typeDecls.Select(d => d.Name));
        knownTypeNames.UnionWith(typeAliasDecls.Select(declaration => declaration.Name));
        knownTypeNames.UnionWith(zeroCostTypeDecls.Select(declaration => declaration.Name));
        knownTypeNames.UnionWith(_externalOpaqueTypes);
        knownTypeNames.UnionWith(PrimitivePayloadTypeNames);
        knownTypeNames.Add("Unit");

        RegisterTypeAliases(typeAliasDecls);

        foreach (var decl in typeDecls)
        {
            RegisterTypeDeclaration(decl, knownTypeNames, isZeroCost: false);
        }

        foreach (ZeroCostTypeDecl declaration in zeroCostTypeDecls)
        {
            TypeDecl semanticDeclaration = new(
                declaration.Name,
                declaration.TypeParameters,
                [declaration.Constructor])
            {
                Deriving = declaration.Deriving,
            };
            AstSpans.Set(semanticDeclaration, GetSpan(declaration));
            RegisterTypeDeclaration(semanticDeclaration, knownTypeNames, isZeroCost: true);
        }

        foreach (TypeAliasDecl declaration in typeAliasDecls)
        {
            IReadOnlyList<TypeRef> parameters = declaration.TypeParameters
                .Select(parameter => (TypeRef)new TypeRef.TTypeParam(new TypeParameterSymbol(parameter.Name)))
                .ToList();
            _ = ResolveTypeAlias(declaration.Name, parameters);
        }
    }

    private void RegisterTypeAliases(IReadOnlyList<TypeAliasDecl> declarations)
    {
        foreach (TypeAliasDecl declaration in declarations)
        {
            if (BuiltinRegistry.IsReservedTypeName(declaration.Name))
            {
                ReportDiagnostic(GetSpan(declaration), "'Ashes' and built-in runtime types are reserved");
                continue;
            }

            if (_typeAliases.ContainsKey(declaration.Name) || _typeSymbols.ContainsKey(declaration.Name))
            {
                ReportDiagnostic(GetSpan(declaration), $"Duplicate type name '{declaration.Name}'.");
                continue;
            }

            HashSet<string> parameters = new(StringComparer.Ordinal);
            if (declaration.TypeParameters.Any(parameter => !parameters.Add(parameter.Name)))
            {
                ReportDiagnostic(GetSpan(declaration), $"Duplicate type parameter in alias '{declaration.Name}'.");
                continue;
            }

            _typeAliases[declaration.Name] = declaration;
        }
    }

    private void RegisterTypeDeclaration(TypeDecl decl, HashSet<string> knownTypeNames, bool isZeroCost)
    {
        if (BuiltinRegistry.IsReservedTypeName(decl.Name))
        {
            ReportDiagnostic(GetSpan(decl), "'Ashes' and built-in runtime types are reserved");
            return;
        }

        if (_typeSymbols.ContainsKey(decl.Name) || _typeAliases.ContainsKey(decl.Name))
        {
            ReportDiagnostic(GetSpan(decl), $"Duplicate type name '{decl.Name}'.");
            return;
        }

        var declaredOrInferredTypeParameters = decl.TypeParameters.Count > 0
            ? decl.TypeParameters
            : InferImplicitTypeParameters(decl.Name, decl.Constructors, knownTypeNames);

        if (HasDuplicateTypeParameters(decl, declaredOrInferredTypeParameters))
        {
            return; // Do not register an inconsistent type symbol when type parameters are duplicated
        }

        if (decl.Constructors.Count == 0)
        {
            ReportDiagnostic(GetSpan(decl), $"Type '{decl.Name}' must have at least one constructor.");
            return; // Cannot register a usable type symbol without constructors
        }

        var typeParameterSymbols = declaredOrInferredTypeParameters
            .Select(tp => new TypeParameterSymbol(tp.Name))
            .ToList();
        var ctorSymbols = new List<ConstructorSymbol>();
        var typeSymbol = new TypeSymbol(
            Name: decl.Name,
            TypeParameters: typeParameterSymbols,
            Constructors: ctorSymbols,
            DeclaringSyntax: decl with { TypeParameters = declaredOrInferredTypeParameters },
            IsZeroCost: isZeroCost
        );
        // Register the type symbol (and its resolved TNamedType) before resolving field types, so
        // a self-recursive field (`type Tree = | Node(Tree, Tree)`) resolves its own name. The
        // constructor list is filled in place below.
        _typeSymbols[decl.Name] = typeSymbol;
        _typeProvenanceBySymbol[typeSymbol] = ResolveDeclarationProvenance(GetSpan(decl));
        _typeDeclarationSpans.Add(GetSpan(decl));
        _resolvedTypes[decl.Name] = new TypeRef.TNamedType(
            typeSymbol,
            typeParameterSymbols.Select(tp => (TypeRef)new TypeRef.TTypeParam(tp)).ToList());

        RegisterConstructorSymbols(decl, typeSymbol, ctorSymbols);
    }

    private bool HasDuplicateTypeParameters(TypeDecl decl, IReadOnlyList<TypeParameter> typeParameters)
    {
        var seenTypeParams = new HashSet<string>(StringComparer.Ordinal);
        var hasDuplicateTypeParams = false;
        foreach (var tp in typeParameters)
        {
            if (!seenTypeParams.Add(tp.Name))
            {
                ReportDiagnostic(GetSpan(decl), $"Duplicate type parameter '{tp.Name}' in type '{decl.Name}'.");
                hasDuplicateTypeParams = true;
            }
        }

        return hasDuplicateTypeParams;
    }

    private void RegisterConstructorSymbols(TypeDecl decl, TypeSymbol typeSymbol, List<ConstructorSymbol> ctorSymbols)
    {
        var seenCtors = new HashSet<string>(StringComparer.Ordinal);

        foreach (var ctor in decl.Constructors)
        {
            if (!seenCtors.Add(ctor.Name))
            {
                ReportDiagnostic(GetSpan(ctor), $"Duplicate constructor name '{ctor.Name}' in type '{decl.Name}'.");
                continue;
            }

            var ctorSymbol = new ConstructorSymbol(
                Name: ctor.Name,
                ParentType: decl.Name,
                Arity: ctor.Parameters.Count,
                ParameterTypes: ctor.Parameters
                    .Select(fieldType => WithTypeReferenceSpan(GetSpan(ctor), () => ResolveConstructorFieldType(fieldType, typeSymbol)))
                    .ToList(),
                DeclaringSyntax: ctor
            );
            ctorSymbols.Add(ctorSymbol);
            // Constructor names are globally visible (ML/F#-style): a later type's
            // constructor with the same name shadows an earlier one intentionally.
            _constructorSymbols[ctor.Name] = ctorSymbol;
        }
    }

    private void RegisterExternalOpaqueTypes(IReadOnlyList<ExternalDecl> externalDecls)
    {
        foreach (var opaqueType in externalDecls.OfType<ExternalDecl.OpaqueType>())
        {
            if (!_externalOpaqueTypes.Add(opaqueType.Name))
            {
                ReportDiagnostic(GetSpan(opaqueType), $"Duplicate external type '{opaqueType.Name}'.");
            }
            else if (opaqueType.DestructorName is not null)
            {
                _externalResourceTypes[opaqueType.Name] = opaqueType;
            }
        }
    }

    private void RegisterExternalFunctions(IReadOnlyList<ExternalDecl> externalDecls)
    {
        foreach (ExternalDecl.Function function in externalDecls.OfType<ExternalDecl.Function>())
        {
            _externalFunctionDeclarations[function.Name] = function;
        }

        foreach (var function in externalDecls.OfType<ExternalDecl.Function>())
        {
            RegisterExternalFunction(function);
        }

        foreach ((string resourceName, ExternalDecl.OpaqueType declaration) in _externalResourceTypes)
        {
            if (!_externalResourceDestructors.ContainsKey(resourceName)
                && !_invalidExternalResourceDestructors.Contains(resourceName))
            {
                ReportDiagnostic(
                    GetSpan(declaration),
                    $"External resource '{resourceName}' requires destructor '{declaration.DestructorName}' with signature (consume {resourceName}) -> void.",
                    DiagnosticCodes.InvalidExternalResourceDestructor);
            }
        }
    }

    private void RegisterExternalFunction(ExternalDecl.Function function)
    {
        List<ResolvedExternalType?> parameterTypes = function.ParameterTypes
            .Select(type => ResolveExternalParsedType(
                function,
                type,
                allowVoid: false,
                allowBuffer: true,
                allowOut: true,
                allowNativeString: false))
            .ToList();
        ResolvedExternalType? returnType = ResolveExternalParsedType(
            function,
            function.ReturnType,
            allowVoid: true,
            allowBuffer: false,
            allowOut: false,
            allowNativeString: true);
        if (parameterTypes.Any(type => type is null) || returnType is null)
        {
            return;
        }

        List<ResolvedExternalType> resolvedParameters = parameterTypes.Select(type => type!).ToList();
        IReadOnlyList<FfiParameterOwnership> ownerships = ResolveExternalParameterOwnerships(
            function,
            resolvedParameters);
        (string symbolName, string? libraryName) = SplitExternalSymbol(function);
        var irFunction = new IrExternalFunction(
            function.Name,
            symbolName,
            resolvedParameters.Select(type => type.FfiType).ToList(),
            returnType.FfiType,
            libraryName)
        {
            ParameterOwnerships = ownerships,
        };
        irFunction = RegisterExternalResourceDestructor(
            function,
            irFunction,
            resolvedParameters,
            ownerships,
            returnType);
        IReadOnlyList<string> runtimeCapabilities = ResolveExternalRuntimeCapabilities(
            function,
            irFunction.DestructorForResource is not null);
        irFunction = irFunction with { RuntimeCapabilities = runtimeCapabilities };
        _externalFunctions.Add(irFunction);

        IReadOnlyList<TypeRef> sourceParameters = [.. resolvedParameters
            .Where(parameter => parameter.FfiType is not FfiType.Out)
            .Select(parameter => parameter.SourceType)];
        TypeRef sourceResult = BuildExternalResultType(resolvedParameters, returnType);
        TypeRef type = BuildFunctionType(sourceParameters, sourceResult);
        if (type is TypeRef.TFun)
        {
            type = WithCapabilityRow(type, BuiltinCapabilityRow(runtimeCapabilities));
        }
        SetCurrentScopeBinding(function.Name, new Binding.ExternalFunction(irFunction, type));
    }

    private IReadOnlyList<string> ResolveExternalRuntimeCapabilities(
        ExternalDecl.Function function,
        bool isDestructor)
    {
        if (function.Needs is null)
        {
            return isDestructor ? [] : [UnsafeFfiCapabilityName];
        }

        bool valid = function.Needs.TailVar is null;
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (CapabilityRefSyntax capability in function.Needs.Capabilities)
        {
            if (!IsBuiltinRuntimeCapability(capability.Name) || capability.Args.Count != 0)
            {
                valid = false;
                continue;
            }
            names.Add(capability.Name);
        }

        if (!valid)
        {
            ReportDiagnostic(
                GetSpan(function),
                $"External function '{function.Name}' may use only built-in runtime capabilities in a closed needs row.",
                UnknownCapabilityCode);
            return [UnsafeFfiCapabilityName];
        }

        return [.. names];
    }

    private static (string SymbolName, string? LibraryName) SplitExternalSymbol(
        ExternalDecl.Function function)
    {
        string symbolName = function.SymbolName ?? function.Name;
        int atIndex = symbolName.LastIndexOf('@');
        if (atIndex < 0)
        {
            return (symbolName, null);
        }

        string libraryName = symbolName[(atIndex + 1)..];
        return (symbolName[..atIndex], string.IsNullOrWhiteSpace(libraryName) ? null : libraryName);
    }

    private IrExternalFunction RegisterExternalResourceDestructor(
        ExternalDecl.Function function,
        IrExternalFunction irFunction,
        IReadOnlyList<ResolvedExternalType> parameterTypes,
        IReadOnlyList<FfiParameterOwnership> parameterOwnerships,
        ResolvedExternalType returnType)
    {
        IReadOnlyList<ExternalDecl.OpaqueType> resources = _externalResourceTypes.Values
            .Where(resource => string.Equals(resource.DestructorName, function.Name, StringComparison.Ordinal))
            .ToList();
        if (resources.Count == 1
            && IsValidExternalResourceDestructor(resources[0], parameterTypes, parameterOwnerships, returnType))
        {
            string resourceName = resources[0].Name;
            IrExternalFunction destructor = irFunction with { DestructorForResource = resourceName };
            _externalResourceDestructors[resourceName] = destructor;
            return destructor;
        }

        if (resources.Count > 1)
        {
            foreach (ExternalDecl.OpaqueType resource in resources)
            {
                _invalidExternalResourceDestructors.Add(resource.Name);
                ReportDiagnostic(
                    GetSpan(resource),
                    $"External resource destructor '{function.Name}' is assigned to more than one resource type.",
                    DiagnosticCodes.InvalidExternalResourceDestructor);
            }
        }
        return irFunction;
    }

    private IReadOnlyList<FfiParameterOwnership> ResolveExternalParameterOwnerships(
        ExternalDecl.Function function,
        IReadOnlyList<ResolvedExternalType> parameterTypes)
    {
        var result = new List<FfiParameterOwnership>(parameterTypes.Count);
        for (int i = 0; i < parameterTypes.Count; i++)
        {
            ExternalParameterOwnership written = i < function.ParameterOwnerships.Count
                ? function.ParameterOwnerships[i]
                : ExternalParameterOwnership.Unspecified;
            if (parameterTypes[i].FfiType is FfiType.Out)
            {
                if (written != ExternalParameterOwnership.Unspecified)
                {
                    ReportDiagnostic(
                        GetSpan(function),
                        $"External out parameter #{i + 1} of '{function.Name}' cannot use 'borrow' or 'consume'.",
                        DiagnosticCodes.InvalidFfiOutParameter);
                }
                result.Add(FfiParameterOwnership.Unspecified);
                continue;
            }
            bool isResource = IsDeclaredExternalResourceType(parameterTypes[i].SourceType);
            if (isResource && written == ExternalParameterOwnership.Unspecified)
            {
                ReportDiagnostic(
                    GetSpan(function),
                    $"External resource parameter #{i + 1} of '{function.Name}' must be marked 'borrow' or 'consume'.",
                    DiagnosticCodes.InvalidExternalOwnershipMarker);
            }
            else if (!isResource && written != ExternalParameterOwnership.Unspecified)
            {
                ReportDiagnostic(
                    GetSpan(function),
                    $"External ownership marker on parameter #{i + 1} of '{function.Name}' requires a direct resource type.",
                    DiagnosticCodes.InvalidExternalOwnershipMarker);
            }

            result.Add(written switch
            {
                ExternalParameterOwnership.Borrow => FfiParameterOwnership.Borrow,
                ExternalParameterOwnership.Consume => FfiParameterOwnership.Consume,
                _ => FfiParameterOwnership.Unspecified,
            });
        }
        return result;
    }

    private bool IsValidExternalResourceDestructor(
        ExternalDecl.OpaqueType resource,
        IReadOnlyList<ResolvedExternalType> parameterTypes,
        IReadOnlyList<FfiParameterOwnership> parameterOwnerships,
        ResolvedExternalType returnType)
    {
        bool valid = parameterTypes.Count == 1
            && parameterTypes[0].SourceType is TypeRef.TOpaque opaque
            && string.Equals(opaque.Name, resource.Name, StringComparison.Ordinal)
            && parameterOwnerships.Count == 1
            && parameterOwnerships[0] == FfiParameterOwnership.Consume
            && returnType.FfiType is FfiType.Void;
        if (!valid)
        {
            _invalidExternalResourceDestructors.Add(resource.Name);
            ReportDiagnostic(
                GetSpan(resource),
                $"External resource destructor '{resource.DestructorName}' must have signature (consume {resource.Name}) -> void.",
                DiagnosticCodes.InvalidExternalResourceDestructor);
        }
        return valid;
    }

    private bool IsDeclaredExternalResourceType(TypeRef type)
    {
        TypeRef represented = EraseZeroCostTypeRepresentation(type);
        return represented is TypeRef.TOpaque opaque
            && _externalResourceTypes.ContainsKey(opaque.Name);
    }

    private ResolvedExternalType? ResolveExternalParsedType(
        ExternalDecl externalDecl,
        ParsedType parsedType,
        bool allowVoid,
        bool allowBuffer,
        bool allowOut,
        bool allowNativeString)
    {
        if (parsedType is ParsedType.Pointer pointer)
        {
            ResolvedExternalType? pointee = ResolveExternalParsedType(
                externalDecl,
                pointer.Pointee,
                allowVoid: false,
                allowBuffer: false,
                allowOut: false,
                allowNativeString: false);
            return pointee is null
                ? null
                : new ResolvedExternalType(new TypeRef.TPtr(pointee.SourceType), new FfiType.Ptr(pointee.FfiType));
        }

        if (parsedType is ParsedType.Buffer buffer)
        {
            return ResolveExternalBufferType(externalDecl, buffer, allowBuffer);
        }

        if (parsedType is ParsedType.Out output)
        {
            return ResolveExternalOutType(externalDecl, output, allowOut);
        }

        if (parsedType is ParsedType.NativeString nativeString)
        {
            return ResolveExternalNativeStringType(externalDecl, nativeString, allowNativeString);
        }

        if (parsedType is not ParsedType.Named named)
        {
            ReportDiagnostic(GetSpan(externalDecl), "Unsupported external type syntax.");
            return null;
        }

        return named.Name switch
        {
            "Int" => new ResolvedExternalType(new TypeRef.TInt(), new FfiType.Int()),
            "u8" => new ResolvedExternalType(new TypeRef.TUInt(8), new FfiType.UInt(8)),
            "u16" => new ResolvedExternalType(new TypeRef.TUInt(16), new FfiType.UInt(16)),
            "u32" => new ResolvedExternalType(new TypeRef.TUInt(32), new FfiType.UInt(32)),
            "u64" => new ResolvedExternalType(new TypeRef.TUInt(64), new FfiType.UInt(64)),
            "Float" => new ResolvedExternalType(new TypeRef.TFloat(), new FfiType.Float()),
            "f32" => new ResolvedExternalType(new TypeRef.TFloat(), new FfiType.Float32()),
            "Bool" => new ResolvedExternalType(new TypeRef.TBool(), new FfiType.Bool()),
            "Str" => new ResolvedExternalType(new TypeRef.TStr(), new FfiType.Str()),
            "void" when allowVoid => new ResolvedExternalType(_resolvedTypes["Unit"], new FfiType.Void()),
            "void" => ReportVoidParameterExternalType(externalDecl),
            _ when _externalOpaqueTypes.Contains(named.Name) => new ResolvedExternalType(new TypeRef.TOpaque(named.Name), new FfiType.Opaque(named.Name)),
            _ => ResolveDeclaredExternalType(externalDecl, named.Name)
        };
    }

    private ResolvedExternalType? ResolveExternalBufferType(
        ExternalDecl externalDecl,
        ParsedType.Buffer buffer,
        bool allowBuffer)
    {
        if (!allowBuffer)
        {
            ReportDiagnostic(
                GetSpan(externalDecl),
                "FfiBuffer(T) is supported only as a direct external parameter.",
                DiagnosticCodes.InvalidFfiBuffer);
            return null;
        }

        ResolvedExternalType? element = ResolveExternalParsedType(
            externalDecl,
            buffer.Element,
            allowVoid: false,
            allowBuffer: false,
            allowOut: false,
            allowNativeString: false);
        if (element is null)
        {
            return null;
        }

        if (element.FfiType is not FfiType.Opaque opaque
            || element.SourceType is not TypeRef.TOpaque sourceOpaque)
        {
            ReportDiagnostic(
                GetSpan(externalDecl),
                "FfiBuffer(T) requires a copyable opaque external type T.",
                DiagnosticCodes.InvalidFfiBuffer);
            return null;
        }

        if (_externalResourceTypes.ContainsKey(sourceOpaque.Name))
        {
            ReportDiagnostic(
                GetSpan(externalDecl),
                $"FfiBuffer({sourceOpaque.Name}) cannot contain affine external resources.",
                DiagnosticCodes.InvalidFfiBuffer);
            return null;
        }

        return new ResolvedExternalType(
            new TypeRef.TList(element.SourceType),
            new FfiType.Buffer(opaque));
    }

    private ResolvedExternalType? ResolveExternalOutType(
        ExternalDecl externalDecl,
        ParsedType.Out output,
        bool allowOut)
    {
        if (!allowOut)
        {
            ReportDiagnostic(
                GetSpan(externalDecl),
                "out T is supported only as a direct external parameter.",
                DiagnosticCodes.InvalidFfiOutParameter);
            return null;
        }

        ResolvedExternalType? element = ResolveExternalParsedType(
            externalDecl,
            output.Element,
            allowVoid: false,
            allowBuffer: false,
            allowOut: false,
            allowNativeString: true);
        if (element is null)
        {
            return null;
        }
        if (element.FfiType is not (FfiType.Opaque or FfiType.Ptr or FfiType.NativeString))
        {
            ReportDiagnostic(
                GetSpan(externalDecl),
                "out T requires an opaque external type or pointer type T.",
                DiagnosticCodes.InvalidFfiOutParameter);
            return null;
        }

        if (element.FfiType is FfiType.NativeString nativeString)
        {
            if (nativeString.Nullable)
            {
                ReportDiagnostic(
                    GetSpan(externalDecl),
                    "out FfiStr(...) is already nullable and cannot also specify 'nullable'.",
                    DiagnosticCodes.InvalidFfiString);
                return null;
            }
            return new ResolvedExternalType(
                CreateStringResultType(CreateMaybeType(new TypeRef.TStr())),
                new FfiType.Out(nativeString));
        }

        return new ResolvedExternalType(CreateMaybeType(element.SourceType), new FfiType.Out(element.FfiType));
    }

    private ResolvedExternalType? ResolveExternalNativeStringType(
        ExternalDecl declaration,
        ParsedType.NativeString nativeString,
        bool allowNativeString)
    {
        if (!allowNativeString)
        {
            ReportDiagnostic(
                GetSpan(declaration),
                "FfiStr(...) is supported only as an external return or out-parameter element.",
                DiagnosticCodes.InvalidFfiString);
            return null;
        }

        string? destructorSymbol = null;
        string? destructorLibrary = null;
        if (nativeString.Ownership == FfiStringOwnership.Owned)
        {
            if (nativeString.DestructorName is null
                || !_externalFunctionDeclarations.TryGetValue(nativeString.DestructorName, out ExternalDecl.Function? destructor)
                || !IsValidNativeStringDestructor(destructor))
            {
                ReportDiagnostic(
                    GetSpan(declaration),
                    $"Owned FfiStr destructor '{nativeString.DestructorName}' must be an external (*u8) -> void function in the same file.",
                    DiagnosticCodes.InvalidFfiString);
                return null;
            }
            (destructorSymbol, destructorLibrary) = SplitExternalSymbol(destructor);
        }

        TypeRef success = nativeString.Nullable
            ? CreateMaybeType(new TypeRef.TStr())
            : new TypeRef.TStr();
        return new ResolvedExternalType(
            CreateStringResultType(success),
            new FfiType.NativeString(
                nativeString.Nullable,
                nativeString.Ownership == FfiStringOwnership.Owned
                    ? FfiNativeStringOwnership.Owned
                    : FfiNativeStringOwnership.Borrowed,
                destructorSymbol,
                destructorLibrary));
    }

    private static bool IsValidNativeStringDestructor(ExternalDecl.Function destructor) =>
        destructor.ParameterTypes.Count == 1
        && destructor.ParameterTypes[0] is ParsedType.Pointer { Pointee: ParsedType.Named { Name: "u8" } }
        && destructor.ParameterOwnerships.All(ownership => ownership == ExternalParameterOwnership.Unspecified)
        && destructor.ReturnType is ParsedType.Named { Name: "void" };

    private ResolvedExternalType? ResolveDeclaredExternalType(ExternalDecl declaration, string name)
    {
        TypeRef sourceType;
        if (_typeAliases.ContainsKey(name))
        {
            sourceType = ResolveTypeAlias(name, []);
        }
        else if (_typeSymbols.TryGetValue(name, out TypeSymbol? symbol) && symbol.IsZeroCost)
        {
            if (symbol.TypeParameters.Count != 0)
            {
                return ReportUnsupportedExternalType(declaration, name);
            }
            sourceType = new TypeRef.TNamedType(symbol, []);
        }
        else
        {
            return ReportUnsupportedExternalType(declaration, name);
        }

        FfiType? ffiType = FfiTypeForRepresentation(EraseZeroCostTypeRepresentation(sourceType));
        if (ffiType is null)
        {
            return ReportUnsupportedExternalType(declaration, name);
        }
        return new ResolvedExternalType(sourceType, ffiType);
    }

    private static FfiType? FfiTypeForRepresentation(TypeRef type) => type switch
    {
        TypeRef.TInt => new FfiType.Int(),
        TypeRef.TUInt unsigned => new FfiType.UInt(unsigned.Bits),
        TypeRef.TFloat => new FfiType.Float(),
        TypeRef.TBool => new FfiType.Bool(),
        TypeRef.TStr => new FfiType.Str(),
        TypeRef.TOpaque opaque => new FfiType.Opaque(opaque.Name),
        TypeRef.TPtr pointer when FfiTypeForRepresentation(pointer.Pointee) is { } pointee =>
            new FfiType.Ptr(pointee),
        _ => null,
    };

    private ResolvedExternalType? ReportUnsupportedExternalType(ExternalDecl externalDecl, string name)
    {
        ReportDiagnostic(GetSpan(externalDecl), $"Type '{name}' is not supported in external declarations.");
        return null;
    }

    private ResolvedExternalType? ReportVoidParameterExternalType(ExternalDecl externalDecl)
    {
        ReportDiagnostic(GetSpan(externalDecl), "Type 'void' is only supported as an external return type.");
        return null;
    }

    private static TypeRef BuildFunctionType(IReadOnlyList<TypeRef> parameterTypes, TypeRef returnType)
    {
        var result = returnType;
        for (int i = parameterTypes.Count - 1; i >= 0; i--)
        {
            result = new TypeRef.TFun(parameterTypes[i], result);
        }

        return result;
    }

    private static TypeRef BuildExternalResultType(
        IReadOnlyList<ResolvedExternalType> parameterTypes,
        ResolvedExternalType returnType)
    {
        List<TypeRef> components = [];
        if (returnType.FfiType is not FfiType.Void)
        {
            components.Add(returnType.SourceType);
        }
        components.AddRange(parameterTypes
            .Where(parameter => parameter.FfiType is FfiType.Out)
            .Select(parameter => parameter.SourceType));
        return components.Count switch
        {
            0 => returnType.SourceType,
            1 => components[0],
            _ => new TypeRef.TTuple(components),
        };
    }

    private sealed record ResolvedExternalType(TypeRef SourceType, FfiType FfiType);

    private void RegisterBuiltinSymbols()
    {
        foreach (var builtinType in BuiltinRegistry.Types)
        {
            if (_typeSymbols.ContainsKey(builtinType.Name))
            {
                continue;
            }

            var constructors = builtinType.Constructors
                .Select(ctor => new ConstructorSymbol(
                    Name: ctor.Name,
                    ParentType: builtinType.Name,
                    Arity: ctor.ParameterTypes.Count,
                    ParameterTypes: ctor.ParameterTypes,
                    DeclaringSyntax: ctor.DeclaringSyntax,
                    IsBuiltin: true))
                .ToList();

            var typeSymbol = new TypeSymbol(
                Name: builtinType.Name,
                TypeParameters: builtinType.TypeParameters,
                Constructors: constructors,
                DeclaringSyntax: builtinType.DeclaringSyntax,
                IsBuiltin: true);

            _typeSymbols[builtinType.Name] = typeSymbol;
            _typeProvenanceBySymbol[typeSymbol] = new TraitDeclarationProvenance(
                "ashes-core",
                "Ashes.Core",
                $"<builtin:{builtinType.Name}>",
                new TextSpan(0, 0));
            if (string.Equals(builtinType.Name, "List", StringComparison.Ordinal))
            {
                _resolvedTypes[builtinType.Name] = new TypeRef.TNamedType(typeSymbol, [new TypeRef.TTypeParam(typeSymbol.TypeParameters[0])]);
            }
            else if (typeSymbol.TypeParameters.Count > 0)
            {
                _resolvedTypes[builtinType.Name] = new TypeRef.TNamedType(
                    typeSymbol,
                    typeSymbol.TypeParameters.Select(tp => (TypeRef)new TypeRef.TTypeParam(tp)).ToList());
            }
            else
            {
                _resolvedTypes[builtinType.Name] = new TypeRef.TNamedType(typeSymbol, []);
            }
            foreach (var constructor in constructors)
            {
                _constructorSymbols[constructor.Name] = constructor;
                _builtinConstructorSymbols[constructor.Name] = constructor;
            }
        }
    }

    private bool TryResolveConstructorSymbol(
        string name,
        TextSpan contextSpan,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ConstructorSymbol? constructor)
    {
        TraitDeclarationProvenance context = ResolveDeclarationProvenance(contextSpan);
        if (string.Equals(context.PackageId, "ashes-core", StringComparison.Ordinal)
            && _builtinConstructorSymbols.TryGetValue(name, out constructor))
        {
            return true;
        }
        if (!_constructorSymbols.TryGetValue(name, out constructor))
        {
            return false;
        }

        ReportUnimportedConstructor(constructor, contextSpan);
        return true;
    }

    /// <summary>
    /// The module that declares <paramref name="type"/> when code at <paramref name="referenceSpan"/>
    /// may not name it unqualified, or null when it may: a built-in type, a type of the referencing
    /// module, and a type of a module the referencing module imports are visible. Code the stitched
    /// layout cannot place (a synthesized node at offset 0) and code derived for a type declaration,
    /// which carries the declaration's span, are not checked.
    /// </summary>
    private string? FindUnimportedDeclaringModule(TypeSymbol type, TextSpan referenceSpan)
    {
        if (type.IsBuiltin
            || !_typeProvenanceBySymbol.TryGetValue(type, out TraitDeclarationProvenance? declaring))
        {
            return null;
        }

        return FindUnimportedDeclaringModule(declaring, referenceSpan);
    }

    private string? FindUnimportedDeclaringModule(TraitDeclarationProvenance declaring, TextSpan referenceSpan)
    {
        if (_visibleModulesByModule is null
            || referenceSpan.Start == 0
            || _typeDeclarationSpans.Contains(referenceSpan))
        {
            return null;
        }

        string referencing = ReferencingModule(referenceSpan);

        if (string.Equals(referencing, declaring.ModuleName, StringComparison.Ordinal)
            || !_visibleModulesByModule.TryGetValue(referencing, out IReadOnlySet<string>? visible)
            || visible.Contains(declaring.ModuleName))
        {
            return null;
        }

        return declaring.ModuleName;
    }

    /// <summary>
    /// Reports a constructor named unqualified at <paramref name="referenceSpan"/> in a module that
    /// does not import the module declaring it. Each span is reported once.
    /// </summary>
    private void ReportUnimportedConstructor(ConstructorSymbol constructor, TextSpan referenceSpan)
    {
        if (constructor.IsBuiltin
            || _derivedSpans.Contains(referenceSpan)
            || !_typeSymbols.TryGetValue(constructor.ParentType, out TypeSymbol? parent)
            || FindUnimportedDeclaringModule(parent, referenceSpan) is not { } declaringModule
            || !_reportedUnimportedNameSpans.Add(referenceSpan))
        {
            return;
        }

        ReportDiagnostic(
            referenceSpan,
            $"Constructor '{constructor.Name}' is declared in module '{declaringModule}', which this module does not import.",
            DiagnosticCodes.UnimportedModuleName);
    }

    /// <summary>
    /// Reports a type named unqualified in an annotation at <see cref="_typeReferenceSpan"/> in a
    /// module that does not import the module declaring it. Each span is reported once.
    /// </summary>
    private void ReportUnimportedType(TypeSymbol type)
    {
        if (!type.IsBuiltin && _typeProvenanceBySymbol.TryGetValue(type, out TraitDeclarationProvenance? declaring))
        {
            ReportUnimportedType(type.Name, declaring);
        }
    }

    private void ReportUnimportedType(string name, TraitDeclarationProvenance declaring)
    {
        if (_typeReferenceSpan is not { } referenceSpan
            || FindUnimportedDeclaringModule(declaring, referenceSpan) is not { } declaringModule
            || !_reportedUnimportedNameSpans.Add(referenceSpan))
        {
            return;
        }

        ReportDiagnostic(
            referenceSpan,
            $"Type '{name}' is declared in module '{declaringModule}', which this module does not import.",
            DiagnosticCodes.UnimportedModuleName);
    }

    /// <summary>Runs <paramref name="resolve"/> as the resolution of an annotation written at <paramref name="referenceSpan"/>,
    /// so the types it names are checked against the referencing module's imports.</summary>
    private T WithTypeReferenceSpan<T>(TextSpan referenceSpan, Func<T> resolve)
    {
        TextSpan? saved = _typeReferenceSpan;
        _typeReferenceSpan = referenceSpan;
        try
        {
            return resolve();
        }
        finally
        {
            _typeReferenceSpan = saved;
        }
    }

    /// <summary>
    /// Resolves one constructor field's type expression to a <see cref="TypeRef"/>. The declaring
    /// type's own parameters are in scope (a <c>Named</c> matching one resolves to that parameter),
    /// its own name resolves to the recursive <see cref="TypeRef.TNamedType"/>, and everything else
    /// resolves like an ordinary type annotation — primitives, other user/builtin types (including
    /// parameterized ones), function types, and tuples. Field names that denote no known type were
    /// already promoted to implicit type parameters (see <see cref="InferImplicitTypeParameters"/>),
    /// so they resolve through the parameter scope.
    /// </summary>
    private TypeRef ResolveConstructorFieldType(TypeExpr fieldType, TypeSymbol declaringTypeSymbol)
    {
        // A bare reference to the declaring type (`type MapTree(K, V) = | Node(Int, MapTree, ...)`)
        // means the type applied to its own parameters, `MapTree(K, V)` — the idiomatic way to write
        // a self-recursive field. Rewrite such bare names to the explicit application (at any nesting
        // depth) before resolving; every other name resolves as an ordinary annotation.
        return ResolveAnnotationType(ExpandSelfReferences(fieldType, declaringTypeSymbol), declaringTypeSymbol.TypeParameters);
    }

    private static TypeExpr ExpandSelfReferences(TypeExpr typeExpr, TypeSymbol declaringTypeSymbol)
    {
        var ownParams = declaringTypeSymbol.TypeParameters;
        if (ownParams.Count == 0)
        {
            return typeExpr; // a non-parameterized self name already resolves correctly
        }

        TypeExpr SelfApplication() =>
            new TypeExpr.Applied(declaringTypeSymbol.Name, ownParams.Select(tp => (TypeExpr)new TypeExpr.Named(tp.Name)).ToList());

        TypeExpr Rewrite(TypeExpr t) => t switch
        {
            TypeExpr.Named n when string.Equals(n.Name, declaringTypeSymbol.Name, StringComparison.Ordinal) => SelfApplication(),
            TypeExpr.Applied a => new TypeExpr.Applied(a.Name, a.Args.Select(Rewrite).ToList()),
            TypeExpr.Arrow arr => new TypeExpr.Arrow(Rewrite(arr.From), Rewrite(arr.To)) { Needs = arr.Needs },
            TypeExpr.TupleType tup => new TypeExpr.TupleType(tup.Elements.Select(Rewrite).ToList()),
            _ => t
        };

        return Rewrite(typeExpr);
    }

    // Concrete primitive type names that may appear as constructor payloads. A payload naming one of
    // these is a concrete field type, never an implicit type parameter. (The full resolution list also
    // treats the declaring type's own name as concrete — handled per-declaration below.)
    private static readonly HashSet<string> PrimitivePayloadTypeNames =
        new(StringComparer.Ordinal) { "Int", "Bool", "Str", "Bytes", "Float", "BigInt", "Rune" };

    private static IReadOnlyList<TypeParameter> InferImplicitTypeParameters(
        string declaringTypeName,
        IReadOnlyList<TypeConstructor> constructors,
        IReadOnlySet<string> knownTypeNames)
    {
        var typeParameters = new List<TypeParameter>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in constructors.SelectMany(ctor => ctor.Parameters).SelectMany(fieldType => fieldType.MentionedNames()))
        {
            // A name mentioned in a field type is an implicit type parameter only when it denotes no
            // known type. A name of the declaring type itself (a self-recursive field), a primitive,
            // or any other user/builtin type is a *concrete* reference, not a parameter — inferring a
            // parameter for it would over-generalize the constructor (a self-recursive field becomes
            // polymorphic, failing the occurs check when the type is actually built recursively; a
            // concrete field's type is lost). Uppercase or lowercase is irrelevant: `A`, `T`, `V` are
            // conventional parameter names and resolve here precisely because no type is named `A`.
            if (string.Equals(name, declaringTypeName, StringComparison.Ordinal)
                || knownTypeNames.Contains(name))
            {
                continue;
            }

            if (seen.Add(name))
            {
                typeParameters.Add(new TypeParameter(name));
            }
        }

        return typeParameters;
    }

    private static Dictionary<string, TypeRef> CreateTypeParameterMap(TypeSymbol typeSymbol, IReadOnlyList<TypeRef> typeArgs)
    {
        var result = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        for (int i = 0; i < typeSymbol.TypeParameters.Count && i < typeArgs.Count; i++)
        {
            result[typeSymbol.TypeParameters[i].Name] = typeArgs[i];
        }

        return result;
    }

    private TypeRef GetZeroCostTypePayload(TypeRef.TNamedType named)
    {
        Debug.Assert(named.Symbol.IsZeroCost);
        ConstructorSymbol constructor = named.Symbol.Constructors[0];
        return Prune(InstantiateConstructorParameterType(constructor, 0, named));
    }

    private TypeRef EraseZeroCostTypeRepresentation(TypeRef type)
    {
        TypeRef current = Prune(type);
        var seen = new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance);
        while (current is TypeRef.TNamedType { Symbol.IsZeroCost: true } named
            && seen.Add(named.Symbol))
        {
            current = Prune(GetZeroCostTypePayload(named));
        }

        return current;
    }

    /// <summary>
    /// Resolves a written type name and optional type arguments to a <see cref="TypeRef"/>, handling
    /// built-in primitives, declared and built-in named types, and type parameters. Reports a
    /// diagnostic and yields <see cref="TypeRef.TNever"/> on arity mismatch or an unknown name.
    /// </summary>
    public TypeRef ResolveTypeName(string name, IReadOnlyList<TypeRef>? typeArgs = null)
    {
        typeArgs ??= [];
        if (_typeAliases.TryGetValue(name, out TypeAliasDecl? alias))
        {
            ReportUnimportedType(name, ResolveDeclarationProvenance(GetSpan(alias)));
            return ResolveTypeAlias(name, typeArgs);
        }
        if (BuiltinRegistry.TryGetPrimitiveType(name, out var primitiveType))
        {
            if (typeArgs.Count != 0)
            {
                ReportDiagnostic(0, $"Type '{name}' expects 0 type argument(s) but got {typeArgs.Count}.");
                return new TypeRef.TNever();
            }

            return primitiveType;
        }

        if (string.Equals(name, "List", StringComparison.Ordinal))
        {
            if (typeArgs.Count != 1)
            {
                ReportDiagnostic(0, $"Type 'List' expects 1 type argument(s) but got {typeArgs.Count}.");
                return new TypeRef.TNever();
            }

            return new TypeRef.TList(typeArgs[0]);
        }

        if (_externalOpaqueTypes.Contains(name))
        {
            if (typeArgs.Count != 0)
            {
                ReportDiagnostic(0, $"Opaque external type '{name}' expects 0 type argument(s) but got {typeArgs.Count}.");
                return new TypeRef.TNever();
            }
            return new TypeRef.TOpaque(name);
        }

        if (!_typeSymbols.TryGetValue(name, out var sym))
        {
            ReportUnknownTypeName(name);
            return new TypeRef.TNever();
        }

        ReportUnimportedType(sym);

        var expectedArity = sym.TypeParameters.Count;
        if (typeArgs.Count != expectedArity)
        {
            ReportDiagnostic(0, $"Type '{name}' expects {expectedArity} type argument(s) but got {typeArgs.Count}.");
            return new TypeRef.TNever();
        }

        return new TypeRef.TNamedType(sym, typeArgs);
    }

    // An unknown name with no enclosing diagnostic position (a constructor field of a type
    // declaration naming a type declared after it) is reported where the annotation naming it is
    // written, not at the start of the first source the compilation reads.
    private void ReportUnknownTypeName(string name)
    {
        string message = $"Unknown type name '{name}'.";
        if (_diagnosticSpans.Count == 0 && _typeReferenceSpan is TextSpan referenceSpan)
        {
            ReportDiagnostic(referenceSpan, message);
            return;
        }

        ReportDiagnostic(0, message);
    }

    private TypeRef ResolveTypeAlias(string name, IReadOnlyList<TypeRef> typeArgs)
    {
        TypeAliasDecl declaration = _typeAliases[name];
        if (typeArgs.Count != declaration.TypeParameters.Count)
        {
            ReportDiagnostic(
                GetSpan(declaration),
                $"Type alias '{name}' expects {declaration.TypeParameters.Count} type argument(s) but got {typeArgs.Count}.");
            return new TypeRef.TNever();
        }

        int cycleStart = _typeAliasExpansionStack.IndexOf(name);
        if (cycleStart >= 0)
        {
            List<string> cycle = _typeAliasExpansionStack.Skip(cycleStart).Append(name).ToList();
            string cycleText = string.Join(" -> ", cycle);
            string cycleKey = string.Join(
                "\0",
                cycle.Take(cycle.Count - 1).OrderBy(part => part, StringComparer.Ordinal));
            if (_reportedTypeAliasCycles.Add(cycleKey))
            {
                ReportDiagnostic(
                    GetSpan(declaration),
                    $"Recursive type alias cycle: {cycleText}.",
                    DiagnosticCodes.RecursiveTypeAlias);
            }
            return new TypeRef.TNever();
        }

        Dictionary<string, TypeRef>? savedScope = _typeExprParamScope;
        _typeExprParamScope = declaration.TypeParameters
            .Select((parameter, index) => (parameter.Name, Type: typeArgs[index]))
            .ToDictionary(item => item.Name, item => item.Type, StringComparer.Ordinal);
        _typeAliasExpansionStack.Add(name);
        try
        {
            return WithTypeReferenceSpan(GetSpan(declaration), () => ResolveTypeExpr(declaration.Target));
        }
        finally
        {
            _typeAliasExpansionStack.RemoveAt(_typeAliasExpansionStack.Count - 1);
            _typeExprParamScope = savedScope;
        }
    }

    private (int, TypeRef) LowerNullaryConstructor(
        ConstructorSymbol ctor,
        bool stackAllocate = false,
        SourceLocation? location = null,
        LoweredValueRequest request = default,
        Expr? written = null)
    {
        var resultType = InstantiateWrittenAdtType(ctor, written);
        int tag = GetConstructorTag(ctor);
        bool runtimeReuseRequest = RuntimeReuseAllocationMatches(resultType, request);
        bool runtimeManagedCandidate =
            (request.EmitsRuntime(LoweredValueRuntimeRepresentation.Adt)
                || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Record)
                || request.EmitsRuntime(LoweredValueRuntimeRepresentation.TcoAdt)
                || runtimeReuseRequest)
            && (CanRuntimeManageCopyAdt(resultType)
                || CanRuntimeManageAdt(resultType)
                || CanRuntimeManageOwnedChildAdt(resultType)
                || CanRuntimeManageRecursiveCopyAdt(resultType));

        // Allocate ADT heap cell: (1 + 0) * 8 = 8 bytes (tag only, no fields): [ctorTag]
        int ptrTemp = NewTemp();
        ReuseTokenMatch tokenMatch = !stackAllocate
            ? TryConsumeReuseToken(
                0,
                runtimeManagedCandidate,
                listCell: false,
                tagless: IsTaglessConstructor(ctor),
                targetConstructor: ctor.Name,
                location)
            : default;
        if (tokenMatch.Token is { } reuseToken)
        {
            EmitReusedNullaryConstructor(ctor, tag, ptrTemp, reuseToken, location);
        }
        else
        {
            EmitFreshNullaryConstructor(
                ctor,
                tag,
                ptrTemp,
                stackAllocate,
                runtimeManagedCandidate,
                tokenMatch,
                location);
        }
        if (runtimeManagedCandidate)
        {
            MarkRuntimeManagedTemp(ptrTemp);
        }
        return (ptrTemp, resultType);
    }

    private void EmitReusedNullaryConstructor(
        ConstructorSymbol ctor,
        int tag,
        int ptrTemp,
        ReuseToken reuseToken,
        SourceLocation? location)
    {
        // In-place reuse of a dead nullary cell (e.g. Leaf -> Leaf). The result is deliberately NOT
        // registered in _reuseResultTemps: a nullary reuse is speculative — PrepareDirectReuseBody
        // reverts it to a fresh arena AllocAdt when the body turns out to have no structural reuse —
        // and a registered reuse result lets PopOwnershipScope reset the arm's arena under the
        // result (the cell was assumed to sit below the watermark). Once reverted, that reset frees
        // the fresh cell the arm returns: a lookup's `| Empty -> None` handed its caller a `None`
        // in a reclaimed chunk whenever the allocation happened to open one. A nullary cell is
        // cheap to keep above the watermark, so the scope treats it like any fresh allocation.
        EmitRuntimeReuseTokenChildrenDrop(
            reuseToken.Temp,
            reuseToken.RuntimeCleanup);
        Emit(new IrInst.AllocReusing(
            ptrTemp,
            tag,
            0,
            reuseToken.Temp,
            CountedTokenConsumed(reuseToken)));
        RecordReuseTokenDisposition(
            reuseToken,
            ReuseDecisionOutcome.Consumed,
            ReuseDecisionReason.CompatibleTokenConsumed,
            ptrTemp,
            ctor.Name,
            location);
        if (reuseToken.RuntimeManaged)
        {
            RecordReuseFallbackAllocation(
                reuseToken,
                ptrTemp,
                ctor.Name,
                location,
                ReuseDecisionOutcome.Available,
                ReuseDecisionReason.RuntimeUniquenessFallback,
                ReuseFallbackAllocationKind.RuntimeRc);
        }
    }

    private void EmitFreshNullaryConstructor(
        ConstructorSymbol ctor,
        int tag,
        int ptrTemp,
        bool stackAllocate,
        bool runtimeManagedCandidate,
        ReuseTokenMatch tokenMatch,
        SourceLocation? location)
    {
        if (stackAllocate)
        {
            Emit(new IrInst.AllocAdtStack(ptrTemp, tag, 0));
            return;
        }

        if (InCountedReuseSpecialization)
        {
            Emit(new IrInst.AllocAdt(ptrTemp, tag, ctor.Arity, RuntimeManaged: true, Tagless: IsTaglessConstructor(ctor)));
            _reuseResultTemps.Add(ptrTemp);
            return;
        }

        if (FreshCellsBelongInPersistentRegion)
        {
            // Fresh nullary cell inside a reuse specialization belongs in persistent to-space.
            Emit(new IrInst.AllocAdtToSpace(ptrTemp, tag, 0));
            _reuseResultTemps.Add(ptrTemp);
            RecordReuseFallbackAllocation(
                null,
                ptrTemp,
                ctor.Name,
                location,
                ReuseDecisionOutcome.Allocated,
                ReuseFallbackReason(tokenMatch),
                ReuseFallbackAllocationKind.ToSpace,
                fieldCount: 0,
                listCell: false,
                runtimeManaged: false);
            return;
        }

        Emit(new IrInst.AllocAdt(ptrTemp, tag, 0, runtimeManagedCandidate));
        if (ShouldRecordReuseFallback(tokenMatch))
        {
            RecordReuseFallbackAllocation(
                null,
                ptrTemp,
                ctor.Name,
                location,
                ReuseDecisionOutcome.Allocated,
                ReuseFallbackReason(tokenMatch),
                runtimeManagedCandidate
                    ? ReuseFallbackAllocationKind.RuntimeRc
                    : ReuseFallbackAllocationKind.Arena,
                fieldCount: 0,
                listCell: false,
                runtimeManagedCandidate);
        }
    }

    private static Expr BuildConstructorLambda(ConstructorSymbol ctor)
    {
        var paramNames = Enumerable.Range(0, ctor.Arity)
            .Select(i => $"__ctor_arg_{ctor.Name}_{i}")
            .ToArray();

        Expr body = new Expr.Var(ctor.Name);
        foreach (var paramName in paramNames)
        {
            body = new Expr.Call(body, new Expr.Var(paramName));
        }

        for (int i = paramNames.Length - 1; i >= 0; i--)
        {
            body = new Expr.Lambda(paramNames[i], body);
        }

        return body;
    }

    private (int, TypeRef) LowerConstructorApplication(
        ConstructorSymbol ctor,
        List<Expr> args,
        bool stackAllocate = false,
        SourceLocation? location = null,
        LoweredValueRequest request = default,
        Expr? written = null)
    {
        int savedMoveNest = EnterNormalizedParameterMoveNest();
        try
        {
            return LowerConstructorApplicationCore(ctor, args, stackAllocate, location, request, written);
        }
        finally
        {
            LeaveNormalizedParameterMoveNest(savedMoveNest);
        }
    }

    private (int, TypeRef) LowerConstructorApplicationCore(
        ConstructorSymbol ctor,
        List<Expr> args,
        bool stackAllocate,
        SourceLocation? location,
        LoweredValueRequest request,
        Expr? written)
    {
        if (args.Count != ctor.Arity)
        {
            return ReportConstructorArityMismatch(ctor, args);
        }

        var resultType = InstantiateWrittenAdtType(ctor, written);
        bool runtimeReuseRequest = resultType is TypeRef.TNamedType reuseNamed
            && RuntimeReuseAllocationMatches(reuseNamed, request);
        bool runtimeManagedCandidate = resultType is TypeRef.TNamedType named
            && IsRuntimeManagedConstructorCandidate(ctor, args, named, runtimeReuseRequest, request);

        (List<int> argTemps, List<TypeRef> argTypes, List<(int Temp, TypeRef Type)> partDuplicates) =
            LowerConstructorArgumentsKeepingPartDuplicates(ctor, args, resultType, runtimeManagedCandidate, request);
        if (ctor.ParentType is { } parentType && _typeSymbols[parentType].IsZeroCost)
        {
            return (argTemps[0], resultType);
        }
        stackAllocate = stackAllocate && !StackCellWouldHoldFreshCountedField(args, argTemps, argTypes);
        CopyFreshFieldsOfAccumulatedArenaCell(args, argTemps, argTypes, resultType, runtimeManagedCandidate || stackAllocate);
        runtimeManagedCandidate = runtimeManagedCandidate || PlacesCellOwningFreshChildren(args, argTemps, argTypes, resultType, stackAllocate);
        KeepLoopResultPartDuplicatesOfArenaCell(partDuplicates, runtimeManagedCandidate);
        SettleInlineClosureFields(args, argTemps, argTypes, runtimeManagedCandidate);
        PrepareConstructorArgumentOwnership(
            args,
            argTypes,
            argTemps,
            runtimeManagedCandidate,
            request.RuntimeAdtChildBindings,
            resultType);
        NoteLetsBorrowedByArenaCell(args, argTemps, runtimeManagedCandidate);
        CloneNormalizedStringParameterIntoArenaCell(args, argTemps, argTypes, resultType, runtimeManagedCandidate);
        CopyRequestedResultPartsIntoArenaCell(argTemps, argTypes, runtimeManagedCandidate || stackAllocate);

        int tag = GetConstructorTag(ctor);

        // Allocate a tagged heap cell: [ctorTag, field0, field1, ..., fieldN]
        int ptrTemp = AllocateConstructorCell(
            ctor,
            tag,
            stackAllocate,
            runtimeManagedCandidate,
            args,
            argTemps,
            location,
            out bool reuseNode,
            out int consumedTokenTemp);
        EndArenaCellRetains(ptrTemp, argTemps);
        for (int i = 0; i < argTemps.Count; i++)
        {
            bool tagless = IsTaglessConstructor(ctor);
            int fieldTemp = MaterializeSpecializationField(args[i], argTypes[i], argTemps[i], ptrTemp, i, reuseNode, consumedTokenTemp, tagless, resultType);
            Emit(new IrInst.SetAdtField(ptrTemp, i, fieldTemp, tagless));
        }
        if (runtimeManagedCandidate)
        {
            MarkRuntimeManagedTemp(ptrTemp);
        }

        return (ptrTemp, resultType);
    }

    // Without general reference counting (code that may run while a handler's one-shot post is
    // pending) an arena constructor cell releases nothing it holds, so a newly produced
    // reference-counted value stored into a field (a perform's adopted result, or a call's owned
    // result) would outlive every reader. The cell stores an arena copy, and the original is
    // released right away, as an arena cons cell does with such a head. A string is copied flat; a
    // list, tuple, record or variant is copied deep when every value it reaches can be, and is left
    // in place otherwise.
    // A tuple built without general reference counting would be placed on the reference-counted heap
    // to own a newly produced reference-counted element (a perform's adopted result in
    // `(perform Cap.get(Unit), i)`), but its caller, without the contract, takes the result as an
    // arena value and releases nothing: the tuple and the element leaked. The element is replaced by
    // an arena copy first, as an arena constructor cell's field is, so the tuple stays in the arena.
    // A tuple requested on the reference-counted heap that still ends up in the arena (an element it
    // could not own) gets the same copy of the fresh elements it was given for it.
    private void CopyFreshElementsIntoArenaTuple(List<LoweredValue> elements, LoweredValueRequest request)
    {
        if (request.EmitsRuntime(LoweredValueRuntimeRepresentation.Tuple)
            || Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLEFRESHELEMENT") is not null)
        {
            return;
        }

        List<int> temps = elements.ConvertAll(element => element.Temp);
        List<TypeRef> types = elements.ConvertAll(element => element.Type);
        CopyFreshFieldsIntoArenaCell(temps, types);
        for (int i = 0; i < elements.Count; i++)
        {
            if (temps[i] != elements[i].Temp)
            {
                elements[i] = CreateLoweredValue(temps[i], elements[i].Type);
            }
        }
    }

    // An arena cell of a type with no layout yet (`Ok(line)` while the error type is unresolved)
    // storing the string parameter the entry normalization owns keeps a reference nothing releases:
    // no result normalization can own a value of that type. The cell stores an arena copy instead,
    // and the function's return releases the owned parameter behind it.
    private void CloneNormalizedStringParameterIntoArenaCell(
        List<Expr> arguments,
        List<int> argumentTemps,
        IReadOnlyList<TypeRef> argumentTypes,
        TypeRef resultType,
        bool runtimeManagedCell)
    {
        if (runtimeManagedCell
            || Environment.GetEnvironmentVariable("GRC_NO_UNRESOLVEDCELLPARAMCLONE") is not null
            || !ContainsUnresolvedLayoutType(Prune(resultType), []))
        {
            return;
        }

        for (int i = 0; i < argumentTemps.Count; i++)
        {
            if (Prune(argumentTypes[i]) is TypeRef.TStr && IsNormalizedAlwaysReturnedParameterRead(arguments[i]))
            {
                int copiedTemp = NewTemp();
                Emit(new IrInst.CopyOutArena(copiedTemp, argumentTemps[i], -1, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
                argumentTemps[i] = copiedTemp;
                _normalizedParameterClonedIntoArenaTuple = true;
            }
        }
    }

    private void CopyFreshFieldsIntoArenaCell(List<int> argumentTemps, IReadOnlyList<TypeRef> argumentTypes)
    {
        if (GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_ARENACTORFRESHFIELD") is not null)
        {
            return;
        }

        for (int i = 0; i < argumentTemps.Count; i++)
        {
            if (!IsNewlyProducedRcTemp(argumentTemps[i]))
            {
                continue;
            }

            TypeRef fieldType = Prune(argumentTypes[i]);
            if (fieldType is TypeRef.TStr)
            {
                int copiedTemp = NewTemp();
                Emit(new IrInst.CopyOutArena(copiedTemp, argumentTemps[i], -1, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
                ReleaseConsumedOwnedOperand(argumentTemps[i]);
                argumentTemps[i] = copiedTemp;
            }
            else if (IsArenaCopiedFreshAggregateField(fieldType))
            {
                argumentTemps[i] = EmitArenaCopyOfFreshAggregate(argumentTemps[i], fieldType);
            }
        }
    }

    private bool IsArenaCopiedFreshAggregateField(TypeRef fieldType)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACTORFRESHAGGREGATE") is null
            && fieldType is TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType
            && !(fieldType is TypeRef.TNamedType named && BuiltinRegistry.IsResourceTypeName(named.Symbol.Name))
            && IsDeepCopyOutSafeType(fieldType);

    private int EmitArenaCopyOfFreshAggregate(int sourceTemp, TypeRef type)
    {
        int copiedTemp = EmitDeepCopyBehindRelease(sourceTemp, type);
        EmitRuntimeManagedChildDrop(sourceTemp, type);
        _tempOwnershipFacts[sourceTemp] = _tempOwnershipFacts[sourceTemp] with
        {
            Ownership = LoweredTempOwnershipKind.Transferred,
        };
        return copiedTemp;
    }

    private void PrepareConstructorArgumentOwnership(
        IReadOnlyList<Expr> arguments,
        IReadOnlyList<TypeRef> argumentTypes,
        List<int> argumentTemps,
        bool runtimeManagedCandidate,
        IReadOnlyDictionary<string, bool>? childBindings,
        TypeRef cellType)
    {
        BeginArenaCellRetains(runtimeManagedCandidate, arguments);
        RetainRuntimeManagedTcoConstructorArguments(arguments, argumentTypes, argumentTemps, runtimeManagedCandidate, cellType);
        _matchedCellArgument = null;
        if (!runtimeManagedCandidate)
        {
            CopyFreshFieldsIntoArenaCell(argumentTemps, argumentTypes);
            return;
        }

        if (childBindings is null)
        {
            RetainRuntimeManagedOwnedChildArguments(arguments, argumentTypes, argumentTemps);
        }
        else
        {
            PrepareRuntimeManagedAdtChildArguments(arguments, argumentTemps, childBindings);
        }
    }

    // A runtime-RC aggregate owns its RC children. Outside a tail self-call (whose argument context
    // decides per binding whether to move or share, see PrepareRuntimeManagedAdtChildArguments), a
    // child read from a runtime-managed owned binding is retained here: the binding's own scope-exit
    // release still fires, and without the extra reference the aggregate would carry a freed child
    // out of that scope (`let updated = f(xs) in Hit(updated)`).
    private void RetainRuntimeManagedOwnedChildArguments(
        IReadOnlyList<Expr> arguments,
        IReadOnlyList<TypeRef> argumentTypes,
        List<int> argumentTemps)
    {
        for (int index = 0; index < arguments.Count; index++)
        {
            if (arguments[index] is not Expr.Var variable
                || LookupOwnedValue(variable.Name) is not
                { RuntimeManaged: true, IsDropped: false, PerceusPatternOwner: false } info)
            {
                continue;
            }

            // A retain the argument's preparation already took for the cell is the cell's reference.
            if (!IsRetainTakenForCell(argumentTemps[index]))
            {
                argumentTemps[index] = DuplicateRuntimeManagedOwnedValueForTransfer(
                    arguments[index],
                    argumentTemps[index],
                    argumentTypes[index]);
            }

            info.RuntimeDeepUnique = false;
        }
    }

    private void RetainRuntimeManagedTcoConstructorArguments(
        IReadOnlyList<Expr> arguments,
        IReadOnlyList<TypeRef> argumentTypes,
        List<int> argumentTemps,
        bool runtimeManagedCandidate,
        TypeRef cellType)
    {
        for (int index = 0; index < arguments.Count; index++)
        {
            // A parameter, or a heap-typed field read out of one (`pair.current`): the cell keeps
            // a second reference to a child the parameter's own release walks at the back edge.
            // A child the constructor already made its own (retained or copied for a
            // reference-counted parent) holds that reference.
            if ((_patternOwnerNormalizedTemps.Contains(argumentTemps[index])
                    && Environment.GetEnvironmentVariable("GRC_NO_OWNEDCHILDRETAIN") is null)
                || (RenamedClosureLoopParameter(arguments[index], argumentTypes[index]) ?? TryResolveTcoParameterRead(arguments[index], argumentTypes[index], out _)) is not { } local)
            {
                continue;
            }

            _matchedCellArgument = arguments[index];
            if (!IsRuntimeManagedTcoParamSlot(local))
            {
                int pendingSourceTemp = argumentTemps[index];
                argumentTemps[index] = EmitPendingRuntimeManagedConstructorFieldRetain(pendingSourceTemp, local.Slot, out int pendingRetainTemp, LoopParameterClosureOfArenaCell(argumentTypes[index], runtimeManagedCandidate), runtimeManagedCandidate ? null : (argumentTypes[index], cellType));
                if (!runtimeManagedCandidate)
                {
                    DeferArenaCopyOfPendingLoopResultParameter(arguments[index], argumentTypes[index], pendingSourceTemp, pendingRetainTemp);
                }

                NoteOwnFieldParameterRetain(arguments[index], retained: false);
            }
            else if (!runtimeManagedCandidate
                && !(KeepsCallCellParameterRetain(argumentTypes[index], cellType) && !EmitDeepCopyIsComplete(argumentTypes[index]))
                && !IsMatchedCellArgument(argumentTypes[index])
                && TryGetArenaSuccessorDestination(out int destinationSlot))
            {
                argumentTemps[index] = EmitRetainOrArenaCopyForDestination(argumentTemps[index], argumentTypes[index], destinationSlot);
            }
            else
            {
                int readTemp = argumentTemps[index];
                argumentTemps[index] = EmitRuntimeManagedConstructorFieldRetain(
                    readTemp,
                    MayUseEmptyListRepresentation(argumentTypes[index]));
                NoteLoopParameterAggregateRetain(argumentTemps[index]);

                // An arena cell built as a call's argument is no successor cell: the call's result
                // is. The retain is released after the call, as an arena tuple argument's is.
                bool releasedAfterCall = !runtimeManagedCandidate
                    && Environment.GetEnvironmentVariable("GRC_NO_CTORARGRETAIN") is null
                    && (RecordCallArgumentArenaRetain(readTemp, argumentTemps[index], argumentTypes[index])
                        || HoldBranchArgumentCellRetain(readTemp, argumentTemps[index], argumentTypes[index]));
                if (!releasedAfterCall)
                {
                    NoteOwnFieldParameterRetain(arguments[index], retained: true);
                    if (!runtimeManagedCandidate
                        && !KeepLoopResultConstructorFieldRetainOwned(argumentTemps[index], argumentTypes[index])
                        && !KeepCallCellParameterRetain(argumentTemps[index], argumentTypes[index], cellType))
                    {
                        NoteUnbalancedArenaCellRetain(readTemp, argumentTemps[index], argumentTypes[index]);
                    }
                }
            }
        }
    }

    // The loop parameter an arena cell under construction becomes part of, when it is built inside
    // a tail self-call argument whose parameter is not on the reference-counted heap yet.
    private bool TryGetArenaSuccessorDestination(out int destinationSlot)
    {
        destinationSlot = -1;
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENACELLCOPY") is not null
            || _tcoArgumentDestination is not { } destination
            || !ReferenceEquals(destination.Loop, _tcoCtx)
            || _tcoCtx.IsRuntimeManagedSlot(destination.Slot))
        {
            return false;
        }

        destinationSlot = destination.Slot;
        return true;
    }

    // An arena cell holding a part of a reference-counted loop parameter keeps its own reference
    // when its successor parameter ends up on the reference-counted heap, which takes that
    // reference over. A parameter left in the arena releases nothing it holds, so the cell holds an
    // arena copy of the part instead: an arena value never holds the only reference to a
    // reference-counted one.
    private int EmitRetainOrArenaCopyForDestination(int sourceTemp, TypeRef type, int destinationSlot)
    {
        // A part the deep copy would share keeps the retain either way (GRC_NO_ARENACELLPARTCOMPLETE).
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENACELLPARTCOMPLETE") is null && !EmitDeepCopyIsComplete(type))
        {
            return EmitRuntimeManagedConstructorFieldRetain(sourceTemp, MayUseEmptyListRepresentation(type));
        }

        int destinationFlagTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(destinationFlagTemp, 1));
        _pendingRuntimeArgumentFlags[destinationFlagTemp] = destinationSlot;
        int resultSlot = NewLocal();
        string copyLabel = NewLabel("rc_arena_cell_part_copy");
        string doneLabel = NewLabel("rc_arena_cell_part_done");
        Emit(new IrInst.JumpIfFalse(destinationFlagTemp, copyLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitRuntimeManagedConstructorFieldRetain(sourceTemp, MayUseEmptyListRepresentation(type))));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitDeepCopy(sourceTemp, type)));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    private int EmitRuntimeManagedConstructorFieldRetain(int sourceTemp, bool mayBeEmpty)
    {
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, sourceTemp, RuntimeManaged: true, MayBeEmpty: mayBeEmpty));
        return retainedTemp;
    }

    private int EmitPendingRuntimeManagedConstructorFieldRetain(int sourceTemp, int parameterSlot, out int retainedTemp, TypeRef.TFun? keptClosure, (TypeRef Field, TypeRef Cell)? arenaCell)
    {
        int runtimeManagedFlagTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(runtimeManagedFlagTemp, 1));
        _pendingRuntimeArgumentFlags[runtimeManagedFlagTemp] = parameterSlot;

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, sourceTemp));
        string doneLabel = NewLabel("rc_constructor_field_not_retained");
        Emit(new IrInst.JumpIfFalse(runtimeManagedFlagTemp, doneLabel));
        retainedTemp = EmitRuntimeManagedConstructorFieldRetain(sourceTemp, mayBeEmpty: true);
        Emit(new IrInst.StoreLocal(resultSlot, retainedTemp));
        if (keptClosure is not null)
        {
            KeepLoopParameterClosureForTheRound(retainedTemp, keptClosure);
        }
        else if (arenaCell is { } stored && !KeepCallCellParameterRetain(retainedTemp, stored.Field, stored.Cell))
        {
            DeferArenaCopyOfMatchedCellArgument(stored.Field, sourceTemp, retainedTemp);
        }

        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    private (int Temp, TypeRef Type) ReportConstructorArityMismatch(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments)
    {
        TextSpan errorSpan = arguments.Count > 0
            ? GetSpan(arguments[0])
            : GetSpan(constructor.DeclaringSyntax);
        ReportDiagnostic(errorSpan, $"Constructor '{constructor.Name}' expects {constructor.Arity} argument(s) but got {arguments.Count}. Expected shape: {FormatConstructorShape(constructor)}.");
        foreach (Expr argument in arguments)
        {
            LowerExpr(argument);
        }

        return ReturnNeverWithDummyTemp();
    }

    private bool IsRuntimeManagedConstructorCandidate(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType,
        bool runtimeReuseRequest,
        LoweredValueRequest request)
        => request.EmitsRuntime(LoweredValueRuntimeRepresentation.Record)
                && CanRuntimeManageConstructorApplication(
                    constructor,
                    arguments,
                    resultType,
                    request.RuntimeAdtChildBindings)
            || (request.EmitsRuntime(LoweredValueRuntimeRepresentation.Adt)
                    || runtimeReuseRequest)
                && (CanRuntimeManageCopyAdt(resultType)
                    || CanRuntimeManageGenericCopyAdtConstructorApplication(constructor, arguments, resultType)
                    || CanRuntimeManageFreshHeapChildAdtConstructorApplication(constructor, arguments, resultType)
                    || CanRuntimeManageOwnedChildAdtConstructorApplication(
                        constructor,
                        arguments,
                        resultType,
                        request.RuntimeAdtChildBindings)
                    // A positional, single-constructor accumulator shape (e.g. a TCO loop's own state
                    // record) nested as a field of an escaping ADT reaches this same ambient allocation
                    // request too — not only the TCO tail-call-argument path below, which is gated on a
                    // separate, narrower ambient flag. Consulting the same eligibility test here lets a
                    // constructor that embeds one of these as a child field (rather than as its own
                    // loop-carried parameter) still qualify.
                    || CanRuntimeManageTcoOwnedChildAdtConstructorApplication(constructor, arguments, resultType)
                    || CanRuntimeManageRecursiveAdtConstructorApplication(
                        constructor,
                        arguments,
                        resultType,
                        request.RuntimeAdtChildBindings)
                    || runtimeReuseRequest
                        && CanRuntimeReuseAdtConstructorApplication(constructor, arguments, resultType))
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.TcoAdt)
                && CanRuntimeManageTcoOwnedChildAdtConstructorApplication(
                    constructor,
                    arguments,
                    resultType);

    private static bool RuntimeReuseAllocationMatches(
        TypeRef.TNamedType resultType,
        LoweredValueRequest request)
        => request.RuntimeReuseAdtType is { } requested
            && ReferenceEquals(requested.Symbol, resultType.Symbol);

    private bool CanRuntimeReuseAdtConstructorApplication(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType)
    {
        if ((!CanRuntimeManageAdt(resultType)
                && !CanRuntimeManageOwnedChildAdt(resultType)
                && !CanRuntimeManageRecursiveCopyAdt(resultType))
            || arguments.Count != constructor.Arity)
        {
            return false;
        }

        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (CanArenaReset(fieldType)
                || (CanRuntimeManageRecursiveCopyAdt(resultType)
                    && IsFreshConstructorTree(arguments[i], resultType.Symbol))
                || ((CanRuntimeManageAdt(resultType)
                        || CanRuntimeManageOwnedChildAdt(resultType))
                    && arguments[i] is Expr.RecordLit))
            {
                continue;
            }

            if (arguments[i] is not Expr.Var variable
                || !_reuseTokens.Any(token => token.FieldCount == constructor.Arity
                    && token.RuntimeCleanup is { } cleanup
                    && ReferenceEquals(cleanup.Type.Symbol, resultType.Symbol)
                    && cleanup.TransferableFields.ContainsKey(variable.Name)))
            {
                return false;
            }
        }

        return true;
    }

    private void PrepareRuntimeManagedAdtChildArguments(
        IReadOnlyList<Expr> arguments,
        List<int> argumentTemps,
        IReadOnlyDictionary<string, bool>? childBindings)
    {
        if (childBindings is null)
        {
            return;
        }

        for (int i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is not Expr.Var variable
                || !childBindings.TryGetValue(variable.Name, out bool shared)
                || LookupOwnedValue(variable.Name) is not { RuntimeManaged: true, IsDropped: false } info)
            {
                continue;
            }

            if (IsMatchedPartOfOwner(variable, info))
            {
                argumentTemps[i] = EmitRuntimeManagedConstructorFieldRetain(argumentTemps[i], mayBeEmpty: true);
                info.RuntimeDeepUnique = false;
            }
            else if (shared)
            {
                // An empty list has no cell to count the second reference in
                // (`let w = ls(i) in loop(i + 1)(n)(Jobs(w))(w)`, GRC_NO_SHAREDCHILDEMPTYLIST).
                bool mayBeEmpty = Environment.GetEnvironmentVariable("GRC_NO_SHAREDCHILDEMPTYLIST") is null
                    && (info.Type is not { } childType || MayUseEmptyListRepresentation(Prune(childType)));
                argumentTemps[i] = EmitRuntimeManagedConstructorFieldRetain(argumentTemps[i], mayBeEmpty);
                info.RuntimeDeepUnique = false;
            }
            else
            {
                info.ReleaseKind = ResourceReleaseKind.Moved;
            }
        }
    }

    private (List<int> Temps, List<TypeRef> Types) LowerConstructorArguments(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> arguments,
        TypeRef.TNamedType resultType,
        bool runtimeManagedCandidate,
        LoweredValueRequest request)
    {
        request = ConstructorArgumentsRequest(request, runtimeManagedCandidate);
        LoweredValueRuntimeRepresentation childRepresentations =
            request.RuntimeRepresentation
            & ~(LoweredValueRuntimeRepresentation.Adt
                | LoweredValueRuntimeRepresentation.Record);
        bool runtimeManagedAdt =
            runtimeManagedCandidate
            && request.EmitsRuntime(LoweredValueRuntimeRepresentation.Adt);
        if (runtimeManagedAdt)
        {
            childRepresentations |= LoweredValueRuntimeRepresentation.Adt;
        }
        if (runtimeManagedCandidate)
        {
            childRepresentations |= LoweredValueRuntimeRepresentation.Record;
        }
        LoweredValueRequest childRequest = request with
        {
            ConsumerCanOwn = request.ConsumerCanOwn || runtimeManagedCandidate,
            RuntimeRepresentation = childRepresentations,
        };

        var argumentTemps = new List<int>(arguments.Count);
        var argumentTypes = new List<TypeRef>(arguments.Count);
        _constructorArgumentDepth++;
        for (int i = 0; i < arguments.Count; i++)
        {
            HandOverChosenResource(arguments[i]);
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            (int argumentTemp, TypeRef argumentType) = LowerRuntimeManagedConstructorArgument(
                arguments[i],
                fieldType,
                runtimeManagedCandidate,
                childRequest,
                constructor.ParentType is { } parentType && _typeSymbols[parentType].IsZeroCost);
            argumentTemp = RetainEscapingConstructorArgument(
                arguments[i],
                argumentTemp,
                argumentType,
                runtimeManagedCandidate,
                request,
                fieldIndex: i);
            argumentTemps.Add(argumentTemp);
            TypeRef parameterType = InstantiateConstructorParameterType(constructor, i, resultType);
            Unify(parameterType, argumentType);
            argumentTypes.Add(Prune(argumentType));
            MarkResourceStored(arguments[i]);
        }
        _constructorArgumentDepth--;

        return (argumentTemps, argumentTypes);
    }

    /// <summary>
    /// Retains a constructor argument that outlives the scope building the aggregate. Runtime-RC
    /// aggregates own their RC children. An arena aggregate also needs a retained child when an
    /// owning consumer may normalize the aggregate after its pattern root has been released (for
    /// example a TCO function result); purely local arena aggregates borrow instead, since retaining
    /// those would leave no arena-shell drop site. Independently of that, a value that escapes the
    /// current iteration's binding scopes without an owning consumer of the aggregate itself (a tail
    /// self-call argument, which becomes the next iteration's parameter) still carries a
    /// runtime-managed owned binding stored inside it out of that binding's scope: the binding's own
    /// scope-exit release fires at the back edge, so the aggregate needs its own retained reference
    /// or the next iteration reads a freed value.
    /// </summary>
    private int RetainEscapingConstructorArgument(
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        bool runtimeManagedCandidate,
        LoweredValueRequest request,
        int fieldIndex = -1)
    {
        bool owningConsumer = runtimeManagedCandidate
            || request.ConsumerCanOwn
            || _tcoCtx?.InTailPosition == true
            || StoresPartInJoinSuccessorArm(request);
        if (owningConsumer)
        {
            int duplicatedTemp = DuplicatePerceusPatternOwnerForAggregate(argument, argumentTemp);
            if (duplicatedTemp != argumentTemp
                && !runtimeManagedCandidate
                && _tcoCtx?.InTailPosition == true
                && BindsWholeLoopParameter(argument))
            {
                KeepLoopResultCellOwnerDuplicateOwned(duplicatedTemp, argumentType);
            }
            else if (duplicatedTemp != argumentTemp
                && !runtimeManagedCandidate
                && _tcoCtx?.InTailPosition == true
                && LoopResultPartOwnerRuleEnabled)
            {
                _loopResultPartDuplicates?.Add((duplicatedTemp, argumentType));
            }

            if (duplicatedTemp != argumentTemp && !runtimeManagedCandidate)
            {
                RecordArenaSuccessorFieldDuplicate(argument, duplicatedTemp);
            }

            argumentTemp = duplicatedTemp;
        }

        if (!runtimeManagedCandidate && request.TransfersRuntimeManagedChildren)
        {
            int borrowedTemp = argumentTemp;
            argumentTemp = DuplicateRuntimeManagedOwnedValueForTransfer(argument, argumentTemp, argumentType);
            NoteSuccessorLetCellRetain(argument, borrowedTemp, argumentTemp);
            RecordTransferDuplicatedChild(fieldIndex, borrowedTemp, argumentTemp, argumentType);
            NoteLateCopiedCellHeadPartRetain(argument, borrowedTemp, argumentTemp, argumentType, runtimeManagedCandidate);
            NoteConstructorTransferDuplicate(borrowedTemp, argumentTemp, argumentType);
        }

        return argumentTemp;
    }

    // The duplicate a pattern owner took for an arena cell built as a loop function's result
    // (`| root -> Spine(root = root, arguments = [])` in a function whose other arm loops): the
    // return normalizes the cell into a reference-counted copy that retains the field itself, and
    // the arena cell releases nothing. The duplicate goes to an owned slot, released once the
    // function's result holds references of its own.
    // A pattern binding of the whole loop parameter (a catch-all arm's `root` over the matched
    // parameter): its slot was stored from a read of one of the loop's parameter slots. A part matched
    // out of the parameter is released after the result's copy by the copy's own rules.
    private bool BindsWholeLoopParameter(Expr argument)
    {
        if (argument is not Expr.Var variable
            || _tcoCtx is not { } tco
            || Lookup(variable.Name) is not Binding.Local local)
        {
            return false;
        }

        int storeIndex = _inst.FindLastIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == local.Slot);
        return storeIndex >= 0
            && _inst[storeIndex] is IrInst.StoreLocal { Source: var source }
            && _inst.FindLast(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(source))
                is IrInst.LoadLocal { Slot: var readSlot }
            && tco.ParamSlots.Contains(readSlot);
    }

    // A pattern owner's duplicate taken for a part of a loop parameter stored into a loop result cell
    // (`Some(label)` of a record matched out of the list parameter): when the cell stays in the arena
    // nothing releases the duplicate, so it goes to an owned slot, which also makes the return copy the
    // result and release the slot behind the copy. A cell placed on the reference-counted heap owns its
    // field already, and keeping the duplicate owned there as well released it twice.
    private List<(int Temp, TypeRef Type)>? _loopResultPartDuplicates;

    private (List<int> Temps, List<TypeRef> Types, List<(int Temp, TypeRef Type)> PartDuplicates) LowerConstructorArgumentsKeepingPartDuplicates(
        ConstructorSymbol ctor,
        List<Expr> args,
        TypeRef.TNamedType resultType,
        bool runtimeManagedCandidate,
        LoweredValueRequest request)
    {
        List<(int Temp, TypeRef Type)>? saved = _loopResultPartDuplicates;
        _loopResultPartDuplicates = [];
        try
        {
            (List<int> temps, List<TypeRef> types) = LowerConstructorArguments(ctor, args, resultType, runtimeManagedCandidate, request);
            return (temps, types, _loopResultPartDuplicates);
        }
        finally
        {
            _loopResultPartDuplicates = saved;
        }
    }

    // At the return: a result its own rules copy or normalize anyway (another owned value, or a contract
    // type) settles the part's duplicate by those rules, so the slot is withdrawn there; only a result
    // nothing else copies keeps it, which makes the return copy the result and release it behind.
    // Returns whether the result is of the contract's types, as passed in.
    private bool DropPartDuplicateSlotsWhenTheResultCopiesAnyway(int bodyTemp, TypeRef resultType, bool contractResult)
    {
        if (!_generalRcOwnedSlots.Any(owned => owned.PartDuplicate))
        {
            return contractResult;
        }

        bool copiesAnyway = contractResult
            || IsRuntimeManagedResultTemp(bodyTemp)
            || _generalRcOwnedSlots.Any(owned => !owned.PartDuplicate) && !KeepsResultInPlaceWithoutPartDuplicates(bodyTemp, resultType);
        if (copiesAnyway)
        {
            foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots)
            {
                if (owned.PartDuplicate)
                {
                    LeaveWithdrawnPartDuplicateToItsCell(owned.Slot);
                }
            }

            _generalRcOwnedSlots.RemoveAll(owned => owned.PartDuplicate);
        }

        return contractResult;
    }

    // A withdrawn part duplicate's slot is never read, yet its store still reads the duplicate, and the
    // rules that settle a copied cell's retains act only on a retain the cell alone reads
    // (WithdrawLoopParameterRetain, CollectRetainsHeldByCell). The store takes the borrowed value
    // instead, in place, which leaves the cell the duplicate's only reader. A slot some path does read
    // (a back edge releasing it) keeps its store.
    private void LeaveWithdrawnPartDuplicateToItsCell(int slot)
    {
        if (_inst.Exists(instruction => instruction is IrInst.LoadLocal load && load.Slot == slot))
        {
            return;
        }

        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.StoreLocal store
                && store.Slot == slot
                && _inst.FindLast(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == store.Source)
                    is IrInst.RcDup stored)
            {
                _inst[index] = store with { Source = stored.SourceTemp };
            }
        }
    }

    private void KeepLoopResultPartDuplicatesOfArenaCell(List<(int Temp, TypeRef Type)> duplicates, bool cellReferenceCounted)
    {
        if (cellReferenceCounted)
        {
            return;
        }

        foreach ((int temp, TypeRef type) in duplicates)
        {
            if (!CanArenaReset(Prune(type)))
            {
                KeepLoopResultCellOwnerDuplicateOwned(temp, type, partDuplicate: true);
            }
        }
    }

    private static bool LoopResultPartOwnerRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTPARTOWNERDUP") is null;

    private void KeepLoopResultCellOwnerDuplicateOwned(int duplicatedTemp, TypeRef argumentType, bool partDuplicate = false)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTCELLOWNERDUP") is not null
            || ContainsUnresolvedLayoutType(Prune(argumentType), []))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, duplicatedTemp));
        NoteLoopResultOwnerDuplicateMarker(duplicatedTemp, ownedSlot);
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(argumentType));
        if (partDuplicate)
        {
            _generalRcOwnedSlots[_generalRcOwnedSlots.IndexOf(owned)] = owned with { PartDuplicate = true };
        }
    }

    // A constructor argument lowered as the field it becomes: a cell built as the argument itself
    // knows it is a field of the value (KeepLoopResultFieldCellHeadDuplicateOwned).
    private LoweredValue LowerConstructorFieldElement(Expr argument, LoweredValueRequest request, bool escapesArenaParent, bool tailTransparent, bool runtimeManagedParent, TypeRef fieldType)
    {
        Expr? savedLoopResultConstructorField = EnterLoopResultConstructorField(argument, runtimeManagedParent || tailTransparent);
        Expr? savedLoopResultNestedCell = EnterLoopResultNestedCell(argument, runtimeManagedParent || tailTransparent);
        // The parent still has to construct its cell after evaluating this field.
        // A recursive call here must return rather than jump past that construction.
        // Only an erased zero-cost constructor has no remaining construction.
        using TcoTailPositionScope tailPosition = new(tailTransparent ? null : _tcoCtx);
        Expr? savedConstructorFieldArgument = _constructorFieldArgument;
        TypeRef? savedConstructorFieldType = _constructorFieldType;
        (_constructorFieldArgument, _constructorFieldType) = (argument, fieldType);
        try
        {
            return LowerArenaAggregateElement(argument, request, escapesArenaParent);
        }
        finally
        {
            (_constructorFieldArgument, _constructorFieldType) = (savedConstructorFieldArgument, savedConstructorFieldType);
            _loopResultConstructorField = savedLoopResultConstructorField;
            _loopResultNestedCell = savedLoopResultNestedCell;
        }
    }

    private (int Temp, TypeRef Type) LowerRuntimeManagedConstructorArgument(
        Expr argument,
        TypeRef fieldType,
        bool runtimeManagedParent,
        LoweredValueRequest parentRequest,
        bool tailTransparent = false)
    {
        LoweredValueRequest request = BuildRuntimeManagedConstructorArgumentRequest(
            argument,
            fieldType,
            runtimeManagedParent,
            parentRequest);
        LoweredValue LowerField() => LowerConstructorFieldElement(argument, request, !runtimeManagedParent && EscapesArenaParent(parentRequest), tailTransparent, runtimeManagedParent, fieldType);
        LoweredValue loweredValue = runtimeManagedParent ? LowerField() : ArenaFieldElementReadingEvidence(argument, LowerField);
        if (runtimeManagedParent && fieldType is TypeRef.TBytes)
        {
            loweredValue = NormalizeRuntimeManagedBytesValue(loweredValue);
        }

        (int Temp, TypeRef Type) lowered = loweredValue.AsPair();
        if (runtimeManagedParent && IsRuntimeManagedResultTemp(lowered.Temp) && IsNormalizedAlwaysReturnedParameterRead(argument))
        {
            // A reference-counted child may be stored as it is: the parent may take the owned
            // parameter over.
            _normalizedParameterMovedIntoAggregate = true;
        }

        if (runtimeManagedParent && IsNormalizedAlwaysReturnedParameterRead(argument))
        {
            // Whichever way the field is stored below, the reference-counted parent may keep the
            // owned parameter as it is.
            NoteNormalizedStringParameterTakenOver();
        }

        if (runtimeManagedParent
            && Prune(fieldType) is TypeRef.TStr
            && !IsRuntimeManagedResultTemp(lowered.Temp)
            && IsMaterializableStringChildRead(argument))
        {
            // A borrowed string is copied into an owned one the parent releases with itself.
            int materializedTemp = NewTemp();
            Emit(new IrInst.CopyOutArena(
                materializedTemp,
                lowered.Temp,
                TcoRuntimeManagedCopySize(fieldType),
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
            MarkRuntimeManagedTemp(materializedTemp);
            return (materializedTemp, lowered.Type);
        }

        if (runtimeManagedParent
            && TryOwnPatternBoundStringChild(argument, fieldType, lowered.Temp, out int ownedStringTemp))
        {
            return (ownedStringTemp, lowered.Type);
        }

        return runtimeManagedParent
            ? OwnRuntimeManagedConstructorChild(argument, fieldType, lowered)
            : lowered;
    }

    private (int Temp, TypeRef Type) OwnRuntimeManagedConstructorChild(
        Expr argument,
        TypeRef fieldType,
        (int Temp, TypeRef Type) lowered)
    {
        if (!IsRuntimeManagedResultTemp(lowered.Temp) && RequiresRuntimeManagedChildCopy(fieldType))
        {
            // The parent owns every child it stores: a child that is not already reference-counted
            // (a list, tuple, or aggregate read out of a pattern owner, or an arena value) is
            // cloned into an owned graph, and the clone carries its own reference, so no
            // pattern-owner duplicate is taken on top of it.
            int normalizedTemp = EmitRuntimeManagedTcoDeepCopy(lowered.Temp, fieldType);
            ReleaseNormalizedFieldConstructorDuplicates(lowered.Temp, normalizedTemp, fieldType);
            MarkRuntimeManagedTemp(normalizedTemp);
            _patternOwnerNormalizedTemps.Add(normalizedTemp);
            return (normalizedTemp, lowered.Type);
        }

        return IsNormalizedAlwaysReturnedParameterRead(argument)
            ? (RetainRepeatedNormalizedParameterMove(lowered.Temp, lowered.Type), lowered.Type)
            : lowered;
    }

    // The field types whose non-reference-counted child a runtime-managed parent clones into an
    // owned graph before storing it: a list, tuple, or aggregate the runtime-managed deep copy
    // reproduces completely. A string child is retained instead, and a scalar is stored inline.
    private bool RequiresRuntimeManagedChildCopy(TypeRef fieldType)
    {
        TypeRef pruned = Prune(fieldType);
        if (CanArenaReset(pruned))
        {
            return false;
        }

        return pruned switch
        {
            TypeRef.TList list => CanRuntimeManageTcoListElement(list.Element),
            TypeRef.TTuple tuple => IsRuntimeOwnedCopyTupleLayout(tuple),
            TypeRef.TNamedType named => CanCopyOutAdt(named, out _) || CanRuntimeManageTcoAdt(named),
            _ => false,
        };
    }

    // An arena parent built for an escaping position: a function result, or a value whose
    // reference-counted representation was asked for and its layout refused.
    private static bool EscapesArenaParent(LoweredValueRequest parentRequest)
        => parentRequest.TransfersRuntimeManagedChildren
            || parentRequest.EmitsRuntime(LoweredValueRuntimeRepresentation.Tuple);

    // The representation a constructor field's producer may emit: a fresh producer of the field's
    // type stores an owned value straight into a runtime-managed parent.
    private LoweredValueRequest BuildRuntimeManagedConstructorArgumentRequest(
        Expr argument,
        TypeRef fieldType,
        bool runtimeManagedParent,
        LoweredValueRequest parentRequest)
    {
        return parentRequest
            .AddRuntime(
                runtimeManagedParent
                    && (fieldType is TypeRef.TStr
                        || fieldType is TypeRef.TVar or TypeRef.TTypeParam)
                    && IsRuntimeRcStringProducer(argument)
                    && IsRuntimeRcClosureCaptureSafeStringProducer(argument),
                LoweredValueRuntimeRepresentation.String)
            .AddRuntime(
                runtimeManagedParent
                    && (fieldType is TypeRef.TBytes
                        || fieldType is TypeRef.TVar or TypeRef.TTypeParam)
                    && IsRuntimeRcBytesProducer(argument)
                    && IsRuntimeRcClosureCaptureSafeBytesProducer(argument),
                LoweredValueRuntimeRepresentation.Bytes)
            .AddRuntime(
                runtimeManagedParent
                    && (fieldType is TypeRef.TBigInt
                        || fieldType is TypeRef.TVar or TypeRef.TTypeParam)
                    && IsRuntimeRcBigIntProducer(argument)
                    && IsRuntimeRcClosureCaptureSafeBigIntProducer(argument),
                LoweredValueRuntimeRepresentation.BigInt)
            .AddRuntime(
                runtimeManagedParent
                    && (fieldType is TypeRef.TList
                        || fieldType is TypeRef.TVar or TypeRef.TTypeParam)
                    && IsFreshListConstructionExpression(argument),
                LoweredValueRuntimeRepresentation.List)
            .AddRuntime(
                runtimeManagedParent
                    && (fieldType is TypeRef.TTuple
                        || fieldType is TypeRef.TVar or TypeRef.TTypeParam)
                    && argument is Expr.TupleLit,
                LoweredValueRuntimeRepresentation.Tuple)
            .AddRuntime(
                runtimeManagedParent
                    && (fieldType is TypeRef.TFun && IsRuntimeRcOwningClosureExpression(argument)
                        || fieldType is TypeRef.TVar or TypeRef.TTypeParam && ClosureOwnsEscapingCaptures(argument)),
                LoweredValueRuntimeRepresentation.Closure)
            .WithRuntimeAdtContext(parentRequest.RuntimeAdtChildBindings);
    }

    /// <summary>
    /// Allocates the tagged cell for a constructor application, choosing between in-place reuse,
    /// stack allocation, to-space allocation (inside a reuse specialization), and a plain arena
    /// allocation. Returns the cell temp; <paramref name="reuseNode"/> and
    /// <paramref name="consumedTokenTemp"/> report whether (and which) reuse token was consumed.
    /// </summary>
    private int AllocateConstructorCell(
        ConstructorSymbol ctor,
        int tag,
        bool stackAllocate,
        bool runtimeManagedCandidate,
        IReadOnlyList<Expr> arguments,
        List<int> argumentTemps,
        SourceLocation? location,
        out bool reuseNode,
        out int consumedTokenTemp)
    {
        int ptrTemp = NewTemp();
        reuseNode = false;
        consumedTokenTemp = -1;
        ReuseTokenMatch tokenMatch = !stackAllocate
            ? TryConsumeReuseToken(
                ctor.Arity,
                runtimeManagedCandidate,
                listCell: false,
                tagless: IsTaglessConstructor(ctor),
                targetConstructor: ctor.Name,
                location)
            : default;
        if (tokenMatch.Token is { } reuseToken)
        {
            consumedTokenTemp = reuseToken.Temp;
            EmitReusedConstructorCell(
                ctor,
                tag,
                ptrTemp,
                arguments,
                argumentTemps,
                reuseToken,
                location);
            reuseNode = true;
        }
        else
        {
            EmitFreshConstructorCell(
                ctor,
                tag,
                ptrTemp,
                stackAllocate,
                runtimeManagedCandidate,
                tokenMatch,
                location);
        }

        return ptrTemp;
    }

    private void EmitReusedConstructorCell(
        ConstructorSymbol ctor,
        int tag,
        int ptrTemp,
        IReadOnlyList<Expr> arguments,
        List<int> argumentTemps,
        ReuseToken reuseToken,
        SourceLocation? location)
    {
        // The arguments were lowered before this call, so overwriting the dead cell is safe.
        HashSet<int> transferredFields = PrepareRuntimeReuseTransferredChildren(
            arguments,
            argumentTemps,
            reuseToken.Temp,
            reuseToken.RuntimeCleanup);
        EmitRuntimeReuseTokenChildrenDrop(
            reuseToken.Temp,
            reuseToken.RuntimeCleanup,
            transferredFields);
        Emit(new IrInst.AllocReusing(
            ptrTemp,
            tag,
            ctor.Arity,
            reuseToken.Temp,
            CountedTokenConsumed(reuseToken),
            Tagless: IsTaglessConstructor(ctor)));
        _reuseResultTemps.Add(ptrTemp);
        RecordReuseTokenDisposition(
            reuseToken,
            ReuseDecisionOutcome.Consumed,
            ReuseDecisionReason.CompatibleTokenConsumed,
            ptrTemp,
            ctor.Name,
            location);
        if (reuseToken.RuntimeManaged)
        {
            RecordReuseFallbackAllocation(
                reuseToken,
                ptrTemp,
                ctor.Name,
                location,
                ReuseDecisionOutcome.Available,
                ReuseDecisionReason.RuntimeUniquenessFallback,
                ReuseFallbackAllocationKind.RuntimeRc);
        }
    }

    private void EmitFreshConstructorCell(
        ConstructorSymbol ctor,
        int tag,
        int ptrTemp,
        bool stackAllocate,
        bool runtimeManagedCandidate,
        ReuseTokenMatch tokenMatch,
        SourceLocation? location)
    {
        if (stackAllocate)
        {
            Emit(new IrInst.AllocAdtStack(ptrTemp, tag, ctor.Arity, IsTaglessConstructor(ctor)));
            return;
        }

        if (InCountedReuseSpecialization)
        {
            Emit(new IrInst.AllocAdt(ptrTemp, tag, ctor.Arity, RuntimeManaged: true, Tagless: IsTaglessConstructor(ctor)));
            _reuseResultTemps.Add(ptrTemp);
            return;
        }

        if (FreshCellsBelongInPersistentRegion)
        {
            // New cells in a reuse specialization belong in persistent to-space.
            Emit(new IrInst.AllocAdtToSpace(ptrTemp, tag, ctor.Arity, IsTaglessConstructor(ctor)));
            _reuseResultTemps.Add(ptrTemp);
            RecordReuseFallbackAllocation(
                null,
                ptrTemp,
                ctor.Name,
                location,
                ReuseDecisionOutcome.Allocated,
                ReuseFallbackReason(tokenMatch),
                ReuseFallbackAllocationKind.ToSpace,
                ctor.Arity,
                listCell: false,
                runtimeManaged: false);
            return;
        }

        Emit(new IrInst.AllocAdt(ptrTemp, tag, ctor.Arity, runtimeManagedCandidate, IsTaglessConstructor(ctor)));
        if (ShouldRecordReuseFallback(tokenMatch))
        {
            RecordReuseFallbackAllocation(
                null,
                ptrTemp,
                ctor.Name,
                location,
                ReuseDecisionOutcome.Allocated,
                ReuseFallbackReason(tokenMatch),
                runtimeManagedCandidate
                    ? ReuseFallbackAllocationKind.RuntimeRc
                    : ReuseFallbackAllocationKind.Arena,
                ctor.Arity,
                listCell: false,
                runtimeManagedCandidate);
        }
    }

    private HashSet<int> PrepareRuntimeReuseTransferredChildren(
        IReadOnlyList<Expr> arguments,
        List<int> argumentTemps,
        int tokenTemp,
        RuntimeReuseCleanup? runtimeCleanup)
    {
        var transferredFields = new HashSet<int>();
        if (runtimeCleanup is not { } cleanup)
        {
            return transferredFields;
        }

        for (int i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is not Expr.Var variable
                || !cleanup.TransferableFields.TryGetValue(variable.Name, out int sourceField))
            {
                continue;
            }

            argumentTemps[i] = EmitRuntimeReuseTransferredChild(
                argumentTemps[i],
                tokenTemp);
            transferredFields.Add(sourceField);
            if (LookupOwnedValue(variable.Name) is { IsDropped: false } info)
            {
                info.ReleaseKind = ResourceReleaseKind.Moved;
            }
        }

        return transferredFields;
    }

    private int EmitRuntimeReuseTransferredChild(int childTemp, int tokenTemp, bool mayBeEmpty = false)
    {
        int resultSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int hasTokenTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasTokenTemp, tokenTemp, zeroTemp));
        string duplicateLabel = NewLabel("reuse_child_duplicate");
        string continueLabel = NewLabel("reuse_child_continue");
        Emit(new IrInst.JumpIfFalse(hasTokenTemp, duplicateLabel));
        Emit(new IrInst.StoreLocal(resultSlot, childTemp));
        Emit(new IrInst.Jump(continueLabel));
        Emit(new IrInst.Label(duplicateLabel));
        int duplicatedTemp = NewTemp();
        Emit(new IrInst.RcDup(duplicatedTemp, childTemp, RuntimeManaged: true, MayBeEmpty: mayBeEmpty));
        Emit(new IrInst.StoreLocal(resultSlot, duplicatedTemp));
        Emit(new IrInst.Label(continueLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    /// <summary>
    /// A FRESH heap leaf field of a reuse-built node (a Map key/value produced from the spec's
    /// newKey/newValue input, on insert OR update) must be copied into the persistent blob, or it
    /// dangles past the per-iteration reset (the node survives, but the field would point into
    /// reclaimed scratch). Fields taken from the matched accumulator (pattern bindings) are already
    /// persistent and are NOT copied — identified by the field argument being a variable that is
    /// not one of the spec's fresh-input names (see <c>_specFreshInputNames</c>, propagated through
    /// inlined helpers). Any non-variable field expression (a value computed in the arm, e.g. an
    /// upsert's onHit(value) call) is fresh arena scratch and must be materialized as well —
    /// over-materializing an already-persistent value only costs a copy, never correctness.
    /// Returns the (possibly persisted) field temp to store into the cell.
    /// </summary>
    /// <remarks>
    /// The cell holds the copy, never the source: a source the caller owns (a closure's result
    /// normalized to an owned reference-counted value, say) is released once it is copied, directly
    /// or, for an inlined helper's parameter, once the helper body is lowered.
    /// </remarks>
    private int MaterializeSpecializationField(Expr argExpr, TypeRef argType, int fieldTemp, int ptrTemp, int fieldIndex, bool reuseNode, int consumedTokenTemp, bool tagless, TypeRef resultType)
    {
        int materialized = MaterializeSpecializationFieldCopy(argExpr, argType, fieldTemp, ptrTemp, fieldIndex, reuseNode, consumedTokenTemp, tagless, resultType);
        if (materialized != fieldTemp)
        {
            ReleaseMaterializedFieldSource(argExpr, argType, fieldTemp);
        }

        return materialized;
    }

    private int MaterializeSpecializationFieldCopy(Expr argExpr, TypeRef argType, int fieldTemp, int ptrTemp, int fieldIndex, bool reuseNode, int consumedTokenTemp, bool tagless, TypeRef resultType)
    {
        if (!_inSpecialization || _specFreshInputNames is null
            || (argExpr is Expr.Var fieldVar && !_specFreshInputNames.Contains(fieldVar.Name)))
        {
            return fieldTemp;
        }

        var pruned = Prune(argType);
        if (InCountedReuseSpecialization)
        {
            return CanArenaReset(pruned) || IsCountedSpecializationSelfType(pruned, resultType)
                ? fieldTemp
                : EmitCountedSpecializationFieldCopy(fieldTemp, pruned);
        }

        if (pruned is TypeRef.TStr or TypeRef.TBytes)
        {
            return MaterializeSpecializationStringField(fieldTemp, ptrTemp, fieldIndex, reuseNode, consumedTokenTemp, tagless);
        }

        if (pruned is TypeRef.TTuple tup && tup.Elements.All(CanArenaReset))
        {
            return MaterializeSpecializationTupleField(fieldTemp, ptrTemp, fieldIndex, reuseNode, consumedTokenTemp, tagless, tup.Elements.Count * 8);
        }

        if (pruned is TypeRef.TList list && Prune(list.Element) is TypeRef.TStr elementType)
        {
            // No in-place-reuse primitive exists for a list spine, so always rebuild fresh
            // (matching the tuple insert path above) rather than reuse an update's dead cell.
            return EmitListToSpaceCopy(fieldTemp, elementType);
        }

        // A recursive child (e.g. left/right of a Node) resolves to the accumulator's own type: it is
        // already a to-space/reuse-managed node by construction (the recursive call that produced it
        // is itself part of the specialization), so re-deep-copying it here would be both redundant
        // and — since it synthesizes a self-recursive copier closure — exactly what the loop's reset
        // safety analysis treats as an escaping closure, defeating the per-iteration arena reset this
        // whole mechanism exists to enable. Only a genuinely distinct (non-self) ADT leaf is copied.
        bool isAccumulatorSelfType = pruned is TypeRef.TNamedType selfCandidate
            && Prune(resultType) is TypeRef.TNamedType resultNamed
            && ReferenceEquals(selfCandidate.Symbol, resultNamed.Symbol);
        if (!isAccumulatorSelfType
            && pruned is TypeRef.TNamedType named
            && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            && IsToSpaceCopySafeType(named))
        {
            // Same reasoning as the list case above: no in-place-reuse primitive exists for an
            // arbitrary record/ADT cell, so always rebuild fresh via the general to-space deep
            // copier rather than reuse an update's dead cell.
            return EmitDeepCopyToSpace(fieldTemp, pruned);
        }

        return fieldTemp;
    }

    /// <summary>
    /// The cell an update reads its dead old value from. A reused arena cell is its token, but the
    /// backend leaves a token that turns out reference counted alone and returns a fresh cell, whose
    /// fields hold nothing yet; the token's fields are valid either way. A runtime-managed reuse
    /// may have no token at all, and keeps reading the cell it produced.
    /// </summary>
    private int ReusedCellOldFieldSource(int cellTemp)
    {
        for (int i = _inst.Count - 1; i >= 0 && i >= _inst.Count - 256; i--)
        {
            if (_inst[i] is IrInst.AllocReusing reuse && reuse.Target == cellTemp)
            {
                return reuse.RuntimeManaged ? cellTemp : reuse.TokenTemp;
            }
        }

        return cellTemp;
    }

    private int MaterializeSpecializationStringField(int fieldTemp, int ptrTemp, int fieldIndex, bool reuseNode, int consumedTokenTemp, bool tagless)
    {
        if (reuseNode && ReuseTokenFieldIsDead(consumedTokenTemp, fieldIndex))
        {
            // Update path: reuse the dead old value blob in place when the new string fits and
            // the old blob is provably persistent (a runtime blob-region check in the backend),
            // else materialize fresh. Bounds blob growth to the largest value per cell instead of
            // leaking one blob per update. The variable-size analogue of the tuple CopyFixedInto
            // path below.
            int oldValueTemp = NewTemp();
            Emit(new IrInst.GetAdtField(oldValueTemp, ReusedCellOldFieldSource(ptrTemp), fieldIndex, tagless));
            int persistentField = NewTemp();
            Emit(new IrInst.CopyStringIntoOrFresh(persistentField, oldValueTemp, fieldTemp));
            return persistentField;
        }

        int freshField = NewTemp();
        Emit(new IrInst.CopyOutArenaToSpace(freshField, fieldTemp, -1));
        return freshField;
    }

    private int MaterializeSpecializationTupleField(int fieldTemp, int ptrTemp, int fieldIndex, bool reuseNode, int consumedTokenTemp, bool tagless, int sizeBytes)
    {
        if (reuseNode && ReuseTokenFieldIsDead(consumedTokenTemp, fieldIndex))
        {
            // Update path: the reused node's old value cell is dead. Overwrite its contents in
            // place when it is provably persistent (a runtime blob-region check in the backend),
            // else materialize fresh — so value storage is reused and the blob stays bounded by
            // distinct keys, without overwriting reclaimable main-arena memory in place.
            int oldValueTemp = NewTemp();
            Emit(new IrInst.GetAdtField(oldValueTemp, ReusedCellOldFieldSource(ptrTemp), fieldIndex, tagless));
            int persistentField = NewTemp();
            Emit(new IrInst.CopyFixedIntoOrFresh(persistentField, oldValueTemp, fieldTemp, sizeBytes));
            return persistentField;
        }

        // Insert path: no old cell to reuse — materialize a fresh blob cell (bounded by
        // the number of distinct keys).
        int freshField = NewTemp();
        Emit(new IrInst.CopyOutArenaToSpace(freshField, fieldTemp, sizeBytes));
        return freshField;
    }

    private int GetConstructorTag(ConstructorSymbol ctor)
    {
        var typeSym = _typeSymbols[ctor.ParentType];
        for (int i = 0; i < typeSym.Constructors.Count; i++)
        {
            if (string.Equals(typeSym.Constructors[i].Name, ctor.Name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        throw new InvalidOperationException(
            $"Constructor '{ctor.Name}' not found in its own parent type '{ctor.ParentType}'. This is a compiler invariant violation.");
    }

    private TypeRef.TNamedType InstantiateAdtType(ConstructorSymbol ctor)
    {
        var typeSym = _typeSymbols[ctor.ParentType];
        var freshArgs = typeSym.TypeParameters.Select(_ => (TypeRef)NewTypeVar()).ToList();
        return new TypeRef.TNamedType(typeSym, freshArgs);
    }

    /// <summary>True when the reuse token's field can no longer be referenced on the current
    /// path — unbound (wildcard) or every arm reference already lowered/credited.</summary>
    private bool ReuseTokenFieldIsDead(int tokenTemp, int fieldIndex)
    {
        if (tokenTemp < 0
            || !_reuseTokenFieldBindings.TryGetValue(tokenTemp, out var fields)
            || !fields.TryGetValue(fieldIndex, out var info))
        {
            return true;
        }

        bool dead = _reuseBindingSeenBySlot.GetValueOrDefault(info.Slot) >= info.TotalRefs;
        if (Environment.GetEnvironmentVariable("ASH_DBG_REUSE") is not null)
        {
            Console.Error.WriteLine($"[co23] gate field={fieldIndex} slot={info.Slot} seen={_reuseBindingSeenBySlot.GetValueOrDefault(info.Slot)} total={info.TotalRefs} dead={dead}");
        }

        return dead;
    }
}
