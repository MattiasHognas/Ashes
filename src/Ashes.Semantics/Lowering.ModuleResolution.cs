using System.Diagnostics;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{

    private string ResolveModuleAlias(string moduleName)
    {
        return _moduleAliases.TryGetValue(moduleName, out var resolved) ? resolved : moduleName;
    }

    // Direct lowering can consume already stitched code. Public source layouts instead supply the
    // actual exports of each visible module; an underscore in a local name introduces no namespace.
    private string? QualifiedValueBindingName(Expr.QualifiedVar reference)
    {
        string module = ResolveModuleAlias(reference.Module);
        if (_qualifiedValueScopes is null)
        {
            return _configuration.AllowFlattenedQualifiedValues
                ? $"{ProjectSupport.SanitizeModuleBindingName(module)}_{reference.Name}"
                : null;
        }
        return _qualifiedValueScopes.TryGetValue(ReferencingModule(GetSpan(reference)), out var scope)
            && scope.TryGetValue(module, out IReadOnlySet<string>? exports) && exports.Contains(reference.Name)
                ? $"{ProjectSupport.SanitizeModuleBindingName(module)}_{reference.Name}"
                : null;
    }

    private Binding? LookupQualifiedValue(Expr.QualifiedVar reference) =>
        QualifiedValueBindingName(reference) is { } name ? Lookup(name) : null;

    private (int, TypeRef) LowerQualifiedVar(
        Expr.QualifiedVar qv,
        LoweredValueRequest request)
    {
        if (TryGetTraitMethod(qv, out TraitSymbol trait, out TraitMethodSymbol method))
        {
            return LowerBareTraitMethodReference(qv, trait, method, request);
        }

        if (_capabilitySymbols.TryGetValue(qv.Module, out CapabilitySymbol? declaredCapability))
        {
            return LowerBareCapabilityOperationReference(qv, declaredCapability);
        }

        var resolvedModule = ResolveModuleAlias(qv.Module);

        if (TryLowerBuiltinModuleMember(qv, resolvedModule, out var builtinMember))
        {
            return builtinMember;
        }

        var sanitizedModuleName = ProjectSupport.SanitizeModuleBindingName(resolvedModule);
        // An inlined helper body or a reuse specialization re-lowers an expression outside the
        // declaration scope it was written in, where the stitched module binding is no longer on the
        // scope chain. Membership in the lowered top-level function references proves the binding was
        // already emitted, so resolve it the same way an unqualified backward reference resolves
        // there rather than reporting the module as unknown.
        string? exportedBindingName = QualifiedValueBindingName(qv);
        Binding? exportedBinding = exportedBindingName is null ? null : Lookup(exportedBindingName);
        if (exportedBindingName is not null && (exportedBinding is not null || _topLevelFunctionRefs.ContainsKey(exportedBindingName)))
        {
            return LowerExportedQualifiedBinding(
                qv, resolvedModule, exportedBindingName, exportedBinding, request);
        }

        // A data constructor declared by the aliased module (e.g. `json.JsonInt` where `json` is
        // `Ashes.Text.Json`). Constructors are not module-prefixed like functions are — types are
        // hoisted into the combined source unqualified and stay globally registered in
        // `_constructorSymbols` — so this resolves the same way an unqualified reference to the
        // constructor would, gated on `resolvedModule` actually declaring a constructor by this name
        // (rather than resolving any alias to any same-named constructor from an unrelated module).
        if (TryResolveQualifiedConstructor(qv.Name, resolvedModule, out var qualifiedCtorSym))
        {
            var resolvedCtorReference = LowerConstructorReference(
                qualifiedCtorSym,
                ResolveSourceLocation(AstSpans.GetOrDefault(qv)),
                request,
                qv);
            RecordHoverType(GetSpan(qv), $"{resolvedModule}.{qv.Name}", resolvedCtorReference.Item2);
            return resolvedCtorReference;
        }

        return LowerRemainingQualifiedVar(qv, resolvedModule, sanitizedModuleName);
    }

    // The stitched binding a qualified reference to a project module's export lowers to (see
    // LowerQualifiedVar), so a call through `M.f`, or through the `let f = M.f` alias a selector
    // import stitches in, is resolved to f's function label like a call to f in its own module.
    private bool TryGetExportedQualifiedBindingName(Expr.QualifiedVar reference, out string exportedBindingName)
    {
        exportedBindingName = "";
        if (Environment.GetEnvironmentVariable("GRC_NO_QUALIFIEDCALLEELABEL") is not null
            || BuiltinRegistry.TryGetModule(ResolveModuleAlias(reference.Module), out _))
        {
            return false;
        }

        return TryGetStitchedBindingName(reference, out exportedBindingName);
    }

    // The binding a qualified reference to a function of a library module written in Ashes
    // (`Ashes.Collection.List.map`) lowers to, a member the compiler provides itself excepted.
    private bool TryGetLibraryBindingName(Expr.QualifiedVar reference, out string bindingName)
    {
        bindingName = "";
        return BuiltinRegistry.TryGetModule(ResolveModuleAlias(reference.Module), out BuiltinRegistry.BuiltinModule? module)
            && !module.Members.ContainsKey(reference.Name)
            && TryGetStitchedBindingName(reference, out bindingName);
    }

    private bool TryGetStitchedBindingName(Expr.QualifiedVar reference, out string exportedBindingName)
    {
        exportedBindingName = "";
        if (TryGetTraitMethod(reference, out _, out _)
            || _capabilitySymbols.ContainsKey(reference.Module))
        {
            return false;
        }

        string? candidate = QualifiedValueBindingName(reference);
        if (candidate is null || Lookup(candidate) is null && !_topLevelFunctionRefs.ContainsKey(candidate))
        {
            return false;
        }

        exportedBindingName = candidate;
        return true;
    }

    private (int, TypeRef) LowerRemainingQualifiedVar(
        Expr.QualifiedVar reference,
        string resolvedModule,
        string sanitizedModuleName)
    {
        if (_constructorModulesByName.ContainsKey(resolvedModule))
        {
            return ReportUnknownModuleExport(reference, resolvedModule);
        }

        Binding? binding = Lookup(resolvedModule) ?? Lookup(sanitizedModuleName);
        if (binding is null)
        {
            ReportDiagnostic(GetSpan(reference), $"Unknown module '{reference.Module}'.");
            return ReturnNeverWithDummyTemp();
        }

        return LowerRecordFieldAccessFallback(reference, binding);
    }

    private (int, TypeRef) ReportUnknownModuleExport(Expr.QualifiedVar reference, string moduleName)
    {
        ReportDiagnostic(GetSpan(reference), $"Module '{moduleName}' does not export '{reference.Name}'.");
        return ReturnNeverWithDummyTemp();
    }

    private (int, TypeRef) LowerExportedQualifiedBinding(
        Expr.QualifiedVar reference,
        string resolvedModule,
        string exportedBindingName,
        Binding? exportedBinding,
        LoweredValueRequest request)
    {
        (int, TypeRef) lowered = LowerVar(new Expr.Var(exportedBindingName), request);
        RecordHoverType(
            GetSpan(reference),
            $"{resolvedModule}.{reference.Name}",
            lowered.Item2,
            GetHoverParameterNames(exportedBinding));
        return lowered;
    }

    /// <summary>
    /// Resolves a member of a built-in module. A resource module may also expose non-member names,
    /// so only a non-resource module turns an unknown member into a diagnostic here.
    /// </summary>
    private bool TryLowerBuiltinModuleMember(
        Expr.QualifiedVar qv,
        string resolvedModule,
        out (int, TypeRef) lowered)
    {
        if (!BuiltinRegistry.TryGetModule(resolvedModule, out var builtinModule))
        {
            lowered = default;
            return false;
        }

        if (builtinModule.Members.TryGetValue(qv.Name, out BuiltinRegistry.BuiltinModuleMember? member))
        {
            lowered = ResolveBuiltinModuleMember(builtinModule, qv.Name);
            if (member.IsCallable)
            {
                lowered = LowerBareQualifiedBuiltinFunctionReference(qv.Name, lowered.Item2);
            }
            RecordHoverType(GetSpan(qv), $"{resolvedModule}.{qv.Name}", lowered.Item2);
            return true;
        }

        if (builtinModule.ResourceName is null)
        {
            lowered = StdMemberNotFound(resolvedModule, qv.Name, GetSpan(qv));
            return true;
        }

        lowered = default;
        return false;
    }

    /// <summary>
    /// Resolves <paramref name="name"/> as a data constructor declared by <paramref name="resolvedModule"/>
    /// (an already alias-resolved module name). Constructors are globally registered by name in
    /// <see cref="_constructorSymbols"/> — types are hoisted unqualified into the combined source, so
    /// there is no per-module constructor registry to look them up in directly — so this additionally
    /// checks <see cref="_constructorModulesByName"/> (which module's own `type` declarations actually
    /// introduce this name) to scope the match: a qualified reference resolves only when the aliased
    /// module really declares a constructor by that name, not to an unrelated same-named constructor
    /// declared elsewhere.
    /// </summary>
    private bool TryResolveQualifiedConstructor(string name, string resolvedModule, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ConstructorSymbol? ctorSym)
    {
        if (_constructorSymbols.TryGetValue(name, out var candidate)
            && _constructorModulesByName.TryGetValue(resolvedModule, out var declaredConstructorNames)
            && declaredConstructorNames.Contains(name))
        {
            ctorSym = candidate;
            return true;
        }

        ctorSym = null;
        return false;
    }

    // A bare (uncalled) capability operation reference. Direct application is handled in
    // LowerCall; a first-class operation value eta-expands to a lambda performing the
    // operation, so the perform happens where the value is eventually applied. The expansion
    // needs the operation's arity, so an unsigned operation cannot be used as a value.
    private (int, TypeRef) LowerBareCapabilityOperationReference(Expr.QualifiedVar qv, CapabilitySymbol capabilitySym)
    {
        if (!capabilitySym.Operations.TryGetValue(qv.Name, out var bareOperation))
        {
            ReportDiagnostic(GetSpan(qv), $"Capability '{qv.Module}' has no operation '{qv.Name}'.", UnknownCapabilityCode);
            return ReturnNeverWithDummyTemp();
        }

        if (bareOperation.DeclaredSignature is null)
        {
            ReportDiagnostic(GetSpan(qv), $"Capability operation '{qv.Module}.{qv.Name}' needs an explicit signature to be used as a value.", UnknownCapabilityCode);
            return ReturnNeverWithDummyTemp();
        }

        return LowerExpr(BuildOperationEtaLambda(qv, CountArrows(bareOperation.DeclaredSignature))).AsPair();
    }

    // Record field access fallback: `rec.fieldName` where `rec` is a bound record value.
    // Let-bindings create Binding.Scheme; lambda params create Binding.Local; a receiver
    // captured from an enclosing scope arrives as Binding.Env / Binding.EnvScheme.
    private (int, TypeRef) LowerRecordFieldAccessFallback(Expr.QualifiedVar qv, Binding binding)
    {
        int? recordFieldSlot = null;
        bool receiverIsCaptured = false;
        TypeRef? recordFieldType = null;
        binding = AppliedDictionaryRecordReceiver(qv, binding);
        switch (binding)
        {
            case Binding.Local recordLocal:
                recordFieldSlot = recordLocal.Slot;
                recordFieldType = Prune(recordLocal.Type);
                break;
            case Binding.Scheme recordScheme:
                recordFieldSlot = recordScheme.Slot;
                recordFieldType = Prune(Instantiate(recordScheme.S));
                break;
            case Binding.Env recordEnv:
                recordFieldSlot = recordEnv.Index;
                receiverIsCaptured = true;
                recordFieldType = Prune(recordEnv.Type);
                break;
            case Binding.EnvScheme recordEnvScheme:
                recordFieldSlot = recordEnvScheme.Index;
                receiverIsCaptured = true;
                recordFieldType = Prune(Instantiate(recordEnvScheme.S));
                break;
        }

        if (recordFieldSlot.HasValue && recordFieldType is TypeRef.TVar)
        {
            recordFieldType = ResolveRecordReceiverByFieldName(qv, recordFieldType);
        }

        if (recordFieldSlot.HasValue
            && recordFieldType is TypeRef.TNamedType namedRecordType
            && namedRecordType.Symbol.Constructors.Count == 1
            && namedRecordType.Symbol.Constructors[0].DeclaringSyntax.FieldNames.Count > 0
            && TryLowerRecordFieldLoad(qv, recordFieldSlot.Value, receiverIsCaptured, namedRecordType) is { } fieldResult)
        {
            return fieldResult;
        }

        // `qv.Module` resolved to a value binding (a local/param/let), not a module — this was a
        // record field access that could not be resolved. Give a field-access-oriented message rather
        // than the misleading "does not export": either the receiver's record type is known but lacks
        // the field, or its type is not yet determined here (single-pass inference) and needs an
        // annotation (also the ambiguous case, where more than one record declares this field).
        if (binding is Binding.Local or Binding.Scheme or Binding.Env or Binding.EnvScheme)
        {
            var message = recordFieldType is TypeRef.TNamedType resolvedRecord
                ? $"Record type '{resolvedRecord.Symbol.Name}' has no field '{qv.Name}'."
                : $"Cannot resolve field access '{qv.Module}.{qv.Name}': the type of '{qv.Module}' is not known here. Annotate it, e.g. `let f : Rec -> _ = given ({qv.Module}) -> {qv.Module}.{qv.Name}`.";
            ReportDiagnostic(GetSpan(qv), message);
            return ReturnNeverWithDummyTemp();
        }

        ReportDiagnostic(GetSpan(qv), $"Module '{qv.Module}' does not export '{qv.Name}'.");
        return ReturnNeverWithDummyTemp();
    }

    // Single-pass inference: a parameter's type is often still an unbound type variable at its
    // first use, so `param.field` reached here with an unresolved receiver and fell through to the
    // misleading "does not export" error. Resolve it structurally by field name: if exactly one
    // record type in scope declares a field named `qv.Name`, unify the receiver with a fresh
    // instance of it and proceed. Ambiguous (two records share the field) or unknown falls through
    // to require a type annotation. (A resolved non-record type is left alone — no false unify.)
    private TypeRef ResolveRecordReceiverByFieldName(Expr.QualifiedVar qv, TypeRef recordFieldType)
    {
        var fieldRecordCandidates = _typeSymbols.Values
            .Where(s => s.Constructors.Count == 1
                && s.Constructors[0].DeclaringSyntax.FieldNames.Count > 0
                && s.Constructors[0].DeclaringSyntax.FieldNames.Contains(qv.Name, StringComparer.Ordinal))
            .ToList();
        if (fieldRecordCandidates.Count == 1)
        {
            var candidate = fieldRecordCandidates[0];
            var freshRecordType = new TypeRef.TNamedType(
                candidate,
                candidate.TypeParameters.Select(_ => (TypeRef)NewTypeVar()).ToList());
            Unify(recordFieldType, freshRecordType);
            return Prune(freshRecordType);
        }

        return recordFieldType;
    }

    private (int, TypeRef)? TryLowerRecordFieldLoad(Expr.QualifiedVar qv, int recordSlot, bool receiverIsCaptured, TypeRef.TNamedType namedRecordType)
    {
        var ctor = namedRecordType.Symbol.Constructors[0];
        var fieldNames = ctor.DeclaringSyntax.FieldNames;
        int fieldIdx = -1;
        for (int fi = 0; fi < fieldNames.Count; fi++)
        {
            if (string.Equals(fieldNames[fi], qv.Name, StringComparison.Ordinal))
            {
                fieldIdx = fi;
                break;
            }
        }

        if (fieldIdx < 0)
        {
            return null;
        }

        int baseTemp = NewTemp();
        if (receiverIsCaptured)
        {
            Emit(new IrInst.LoadEnv(baseTemp, recordSlot));
        }
        else
        {
            Emit(new IrInst.LoadLocal(baseTemp, recordSlot));
        }
        int fieldTemp = NewTemp();
        Emit(new IrInst.GetAdtField(fieldTemp, baseTemp, fieldIdx, IsTaglessConstructor(ctor)));
        var fieldType = InstantiateConstructorParameterType(ctor, fieldIdx, namedRecordType);
        RecordHoverType(GetSpan(qv), $"{qv.Module}.{qv.Name}", fieldType);
        _recordFieldReadTypes[(_inst, fieldTemp)] = fieldType;
        return (fieldTemp, fieldType);
    }

    private (int, TypeRef) ResolveBuiltinModuleMember(BuiltinRegistry.BuiltinModule module, string name)
    {
        // Members are grouped into three switches to keep each one small; the groups are
        // disjoint and tried in declaration order.
        var member = module.Members[name];
        return ResolveIoTextAndBigIntBuiltinMember(name, member.Kind)
            ?? ResolveEnvironmentBuiltinMember(name, member.Kind)
            ?? ResolveNetworkBuiltinMember(name, member.Kind)
            ?? ResolveAsyncBuiltinMember(name, member.Kind)
            ?? ResolveBytesBuiltinMember(name, member.Kind)
            ?? ResolveMathBuiltinMember(name, member.Kind)
            ?? ResolveProcessBuiltinMember(name, member.Kind)
            ?? StdMemberNotFound(module.Name, name);
    }

    private (int, TypeRef)? ResolveIoTextAndBigIntBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind)
    {
        return kind switch
        {
            BuiltinRegistry.BuiltinValueKind.Print => LowerQualifiedBuiltinFunctionReference(name, CreatePrintBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.Panic => LowerQualifiedBuiltinFunctionReference(name, CreatePanicBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.Args => LowerProgramArgs(NewTemp(), CreateArgsBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.Write or BuiltinRegistry.BuiltinValueKind.IoWriteBytes or BuiltinRegistry.BuiltinValueKind.WriteLine
                or BuiltinRegistry.BuiltinValueKind.WriteError or BuiltinRegistry.BuiltinValueKind.WriteErrorLine or BuiltinRegistry.BuiltinValueKind.Exit => ResolveDirectIoBuiltinMember(name, kind),
            BuiltinRegistry.BuiltinValueKind.WriteBuffered or BuiltinRegistry.BuiltinValueKind.WriteBufferedLine or BuiltinRegistry.BuiltinValueKind.FlushStdout => ResolveBufferedIoBuiltinMember(name, kind),
            BuiltinRegistry.BuiltinValueKind.ReadLine => LowerQualifiedBuiltinFunctionReference(name, CreateReadLineBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.InternalDeepCopy => LowerQualifiedBuiltinFunctionReference(name, CreateInternalDeepCopyBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ParallelBoth => LowerQualifiedBuiltinFunctionReference(name, CreateParallelBothBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ParallelWithWorkers => LowerQualifiedBuiltinFunctionReference(name, CreateParallelWithWorkersBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.TextUncons or BuiltinRegistry.BuiltinValueKind.TextUnconsText =>
                LowerQualifiedBuiltinFunctionReference(name, (kind == BuiltinRegistry.BuiltinValueKind.TextUncons ? CreateTextUnconsBinding() : CreateTextUnconsTextBinding()).S.Body),
            BuiltinRegistry.BuiltinValueKind.RuneToText or BuiltinRegistry.BuiltinValueKind.RuneToInt or BuiltinRegistry.BuiltinValueKind.RuneFromInt or BuiltinRegistry.BuiltinValueKind.RuneIsAsciiLetter or BuiltinRegistry.BuiltinValueKind.RuneIsAsciiDigit or BuiltinRegistry.BuiltinValueKind.RuneIsAsciiWhiteSpace => ResolveRuneBuiltinMember(kind, name),
            BuiltinRegistry.BuiltinValueKind.RegexCompile => LowerQualifiedBuiltinFunctionReference(name, CreateRegexCompileBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.RegexCompileError => LowerQualifiedBuiltinFunctionReference(name, CreateRegexCompileErrorBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.RegexFind => LowerQualifiedBuiltinFunctionReference(name, CreateRegexFindBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.RegexCaptures => LowerQualifiedBuiltinFunctionReference(name, CreateRegexCapturesBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.RegexSubstitute => LowerQualifiedBuiltinFunctionReference(name, CreateRegexSubstituteBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.TextParseInt => LowerQualifiedBuiltinFunctionReference(name, CreateTextParseIntBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.TextFromInt => LowerQualifiedBuiltinFunctionReference(name, CreateTextFromIntBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.TextFromFloat => LowerQualifiedBuiltinFunctionReference(name, CreateTextFromFloatBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.TextFormatFloat => LowerQualifiedBuiltinFunctionReference(name, CreateTextFormatFloatBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntFromInt => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntFromIntBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntToString => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntToStringBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntToInt => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntToIntBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntFromString => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntFromStringBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntAdd => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntBinaryBinding(IntrinsicKind.BigIntAdd).S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntSub => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntBinaryBinding(IntrinsicKind.BigIntSub).S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntMul => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntBinaryBinding(IntrinsicKind.BigIntMul).S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntDiv => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntBinaryBinding(IntrinsicKind.BigIntDiv).S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntMod => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntBinaryBinding(IntrinsicKind.BigIntMod).S.Body),
            BuiltinRegistry.BuiltinValueKind.BigIntCompare => LowerQualifiedBuiltinFunctionReference(name, CreateBigIntCompareBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.TextToHex => LowerQualifiedBuiltinFunctionReference(name, CreateTextToHexBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.TextAsciiUpper => LowerQualifiedBuiltinFunctionReference(name, CreateTextAsciiCaseBinding(upper: true).S.Body),
            BuiltinRegistry.BuiltinValueKind.TextAsciiLower => LowerQualifiedBuiltinFunctionReference(name, CreateTextAsciiCaseBinding(upper: false).S.Body),
            BuiltinRegistry.BuiltinValueKind.UIntToInt => LowerQualifiedBuiltinFunctionReference(name, CreateUIntToIntBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.UIntFromInt => LowerQualifiedBuiltinFunctionReference(name, CreateUIntFromIntBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.UIntFromInt64 => LowerQualifiedBuiltinFunctionReference(name, CreateUIntFromInt64Binding().S.Body),
            BuiltinRegistry.BuiltinValueKind k when LibmBuiltinKinds.TryGetValue(k, out var libmKind) => LowerQualifiedBuiltinFunctionReference(name, CreateLibmBinding(libmKind).S.Body),
            BuiltinRegistry.BuiltinValueKind.IoReadExact => LowerQualifiedBuiltinFunctionReference(name, CreateReadExactBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ConsoleEnableRaw => LowerQualifiedBuiltinFunctionReference(name, CreateConsoleEnableRawBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ConsoleRestore => LowerQualifiedBuiltinFunctionReference(name, CreateConsoleRestoreBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ConsolePoll => LowerQualifiedBuiltinFunctionReference(name, CreateConsolePollBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ConsoleMonotonicMillis => LowerQualifiedBuiltinFunctionReference(name, CreateConsoleMonotonicMillisBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.TextByteLength => LowerQualifiedBuiltinFunctionReference(name, CreateTextByteLengthBinding().S.Body),
            _ => ResolveFileBuiltinMember(name, kind)
        };
    }

    private (int, TypeRef)? ResolveFileBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind) => kind switch
    {
        BuiltinRegistry.BuiltinValueKind.FileReadText => LowerQualifiedBuiltinFunctionReference(name, CreateFileReadTextBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileReadAllBytes => LowerQualifiedBuiltinFunctionReference(name, CreateFileReadAllBytesBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileMmap => LowerQualifiedBuiltinFunctionReference(name, CreateFileMmapBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileOpen => LowerQualifiedBuiltinFunctionReference(name, CreateFileOpenBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileReadChunk => LowerQualifiedBuiltinFunctionReference(name, CreateFileReadChunkBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileReadLine => LowerQualifiedBuiltinFunctionReference(name, CreateFileReadLineBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileClose => LowerQualifiedBuiltinFunctionReference(name, CreateFileCloseBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileWriteText => LowerQualifiedBuiltinFunctionReference(name, CreateFileWriteTextBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileWriteBytes => LowerQualifiedBuiltinFunctionReference(name, CreateFileWriteBytesBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileExists => LowerQualifiedBuiltinFunctionReference(name, CreateFileExistsBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileReplace => LowerQualifiedBuiltinFunctionReference(name, CreateFileReplaceBinding().S.Body),
        BuiltinRegistry.BuiltinValueKind.FileMakeExecutable => LowerQualifiedBuiltinFunctionReference(name, CreateFileMakeExecutableBinding().S.Body),
        _ => null
    };

    private (int, TypeRef)? ResolveEnvironmentBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind) => kind switch
    {
        BuiltinRegistry.BuiltinValueKind.DirectoryEntries => LowerQualifiedBuiltinFunctionReference(name, CreateDirectoryOperationBinding(IntrinsicKind.DirectoryEntries).S.Body),
        BuiltinRegistry.BuiltinValueKind.DirectoryCreateAll => LowerQualifiedBuiltinFunctionReference(name, CreateDirectoryOperationBinding(IntrinsicKind.DirectoryCreateAll).S.Body),
        BuiltinRegistry.BuiltinValueKind.DirectoryRemoveTree => LowerQualifiedBuiltinFunctionReference(name, CreateDirectoryOperationBinding(IntrinsicKind.DirectoryRemoveTree).S.Body),
        BuiltinRegistry.BuiltinValueKind.EnvironmentCurrentDirectory => LowerQualifiedBuiltinFunctionReference(name, CreateEnvironmentDirectoryBinding(IntrinsicKind.EnvironmentCurrentDirectory).S.Body),
        BuiltinRegistry.BuiltinValueKind.EnvironmentExecutableDirectory => LowerQualifiedBuiltinFunctionReference(name, CreateEnvironmentDirectoryBinding(IntrinsicKind.EnvironmentExecutableDirectory).S.Body),
        BuiltinRegistry.BuiltinValueKind.EnvironmentTemporaryDirectory => LowerQualifiedBuiltinFunctionReference(name, CreateEnvironmentDirectoryBinding(IntrinsicKind.EnvironmentTemporaryDirectory).S.Body),
        BuiltinRegistry.BuiltinValueKind.EnvironmentCacheDirectory => LowerQualifiedBuiltinFunctionReference(name, CreateEnvironmentDirectoryBinding(IntrinsicKind.EnvironmentCacheDirectory).S.Body),
        BuiltinRegistry.BuiltinValueKind.EnvironmentGet => LowerQualifiedBuiltinFunctionReference(name, CreateEnvironmentGetBinding().S.Body),
        _ => null
    };

    private (int, TypeRef) ResolveBufferedIoBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind)
        => LowerQualifiedBuiltinFunctionReference(name, kind switch
        {
            BuiltinRegistry.BuiltinValueKind.WriteBuffered => CreateWriteBufferedBinding(appendNewline: false).S.Body,
            BuiltinRegistry.BuiltinValueKind.WriteBufferedLine => CreateWriteBufferedBinding(appendNewline: true).S.Body,
            BuiltinRegistry.BuiltinValueKind.FlushStdout => CreateFlushStdoutBinding().S.Body,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        });

    private (int, TypeRef) ResolveDirectIoBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind)
        => LowerQualifiedBuiltinFunctionReference(name, kind switch
        {
            BuiltinRegistry.BuiltinValueKind.Write => CreateWriteBinding().S.Body,
            BuiltinRegistry.BuiltinValueKind.IoWriteBytes => CreateWriteBytesBinding().S.Body,
            BuiltinRegistry.BuiltinValueKind.WriteLine => CreateWriteLineBinding().S.Body,
            BuiltinRegistry.BuiltinValueKind.WriteError => CreateWriteErrorBinding(appendNewline: false).S.Body,
            BuiltinRegistry.BuiltinValueKind.WriteErrorLine => CreateWriteErrorBinding(appendNewline: true).S.Body,
            BuiltinRegistry.BuiltinValueKind.Exit => CreateExitBinding().S.Body,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        });

    private (int, TypeRef) ResolveRuneBuiltinMember(BuiltinRegistry.BuiltinValueKind kind, string name)
    {
        TypeRef type = kind switch
        {
            BuiltinRegistry.BuiltinValueKind.RuneToText => CreateRuneToTextBinding().S.Body,
            BuiltinRegistry.BuiltinValueKind.RuneToInt => CreateRuneToIntBinding().S.Body,
            BuiltinRegistry.BuiltinValueKind.RuneFromInt => CreateRuneFromIntBinding().S.Body,
            BuiltinRegistry.BuiltinValueKind.RuneIsAsciiLetter => CreateRunePredicateBinding(IntrinsicKind.RuneIsAsciiLetter).S.Body,
            BuiltinRegistry.BuiltinValueKind.RuneIsAsciiDigit => CreateRunePredicateBinding(IntrinsicKind.RuneIsAsciiDigit).S.Body,
            BuiltinRegistry.BuiltinValueKind.RuneIsAsciiWhiteSpace => CreateRunePredicateBinding(IntrinsicKind.RuneIsAsciiWhiteSpace).S.Body,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return LowerQualifiedBuiltinFunctionReference(name, type);
    }

    private (int, TypeRef)? ResolveNetworkBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind)
    {
        return kind switch
        {
            BuiltinRegistry.BuiltinValueKind.HttpGet => LowerQualifiedBuiltinFunctionReference(name, CreateHttpGetBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.HttpPost => LowerQualifiedBuiltinFunctionReference(name, CreateHttpPostBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTcpConnect => LowerQualifiedBuiltinFunctionReference(name, CreateNetTcpConnectBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTcpSend => LowerQualifiedBuiltinFunctionReference(name, CreateNetTcpSendBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTcpReceive => LowerQualifiedBuiltinFunctionReference(name, CreateNetTcpReceiveBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTcpClose => LowerQualifiedBuiltinFunctionReference(name, CreateNetTcpCloseBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTcpListen => LowerQualifiedBuiltinFunctionReference(name, CreateNetTcpListenBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTcpForkWorkers => LowerQualifiedBuiltinFunctionReference(name, CreateNetForkWorkersBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTcpSetDrainTimeout => LowerQualifiedBuiltinFunctionReference(name, CreateNetSetDrainTimeoutBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTcpAccept => LowerQualifiedBuiltinFunctionReference(name, CreateNetTcpAcceptBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTlsConnect => LowerQualifiedBuiltinFunctionReference(name, CreateNetTlsConnectBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTlsSend => LowerQualifiedBuiltinFunctionReference(name, CreateNetTlsSendBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTlsReceive => LowerQualifiedBuiltinFunctionReference(name, CreateNetTlsReceiveBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTlsClose => LowerQualifiedBuiltinFunctionReference(name, CreateNetTlsCloseBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.NetTlsServerHandshake => LowerQualifiedBuiltinFunctionReference(name, CreateNetTlsServerHandshakeBinding().S.Body),
            _ => null
        };
    }

    private (int, TypeRef)? ResolveAsyncBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind)
    {
        return kind switch
        {
            BuiltinRegistry.BuiltinValueKind.AsyncRun => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncRunBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncTask => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncTaskBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncFromResult => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncFromResultBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncSleep => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncSleepBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncSpawn => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncSpawnBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncAll => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncAllBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncRace => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncRaceBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncScope => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncScopeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncFork => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncForkBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.AsyncJoin => LowerQualifiedBuiltinFunctionReference(name, CreateAsyncJoinBinding().S.Body),
            _ => null
        };
    }

    private (int, TypeRef)? ResolveBytesBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind)
    {
        return kind switch
        {
            BuiltinRegistry.BuiltinValueKind.BytesEmpty => LowerQualifiedBuiltinFunctionReference(name, CreateBytesEmptyBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.FfiCopyBytes => LowerQualifiedBuiltinFunctionReference(name, CreateFfiCopyBytesBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesSingleton => LowerQualifiedBuiltinFunctionReference(name, CreateBytesSingletonBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesLength => LowerQualifiedBuiltinFunctionReference(name, CreateBytesLengthBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesGet => LowerQualifiedBuiltinFunctionReference(name, CreateBytesGetBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesIndexOf => LowerQualifiedBuiltinFunctionReference(name, CreateBytesIndexOfBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesCompare => LowerQualifiedBuiltinFunctionReference(name, CreateBytesCompareBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesScanHash => LowerQualifiedBuiltinFunctionReference(name, CreateBytesScanHashBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesSubText => LowerQualifiedBuiltinFunctionReference(name, CreateBytesSubTextBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesSubView => LowerQualifiedBuiltinFunctionReference(name, CreateBytesSubViewBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesAppend => LowerQualifiedBuiltinFunctionReference(name, CreateBytesAppendBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesAppendByte => LowerQualifiedBuiltinFunctionReference(name, CreateBytesAppendByteBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesAllocate => LowerQualifiedBuiltinFunctionReference(name, CreateBytesAllocateBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesCopyRange => LowerQualifiedBuiltinFunctionReference(name, CreateBytesCopyRangeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesSet => LowerQualifiedBuiltinFunctionReference(name, CreateBytesSetBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesSetU16Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesSetU16LeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesSetU32Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesSetU32LeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesSetU64Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesSetU64LeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesFromList => LowerQualifiedBuiltinFunctionReference(name, CreateBytesFromListBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesFromText => LowerQualifiedBuiltinFunctionReference(name, CreateBytesFromTextBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesHash => LowerQualifiedBuiltinFunctionReference(name, CreateBytesHashBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesU16Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesU16LeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesU32Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesU32LeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesU64Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesU64LeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesGetU16Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesGetU16LeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesGetU32Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesGetU32LeBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.BytesGetU64Le => LowerQualifiedBuiltinFunctionReference(name, CreateBytesGetU64LeBinding().S.Body),
            _ => null
        };
    }

    private (int, TypeRef)? ResolveMathBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind)
    {
        return kind switch
        {
            BuiltinRegistry.BuiltinValueKind.MathToFloat => LowerQualifiedBuiltinFunctionReference(name, CreateMathToFloatBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.MathSqrt => LowerQualifiedBuiltinFunctionReference(name, CreateMathSqrtBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.MathFloor => LowerQualifiedBuiltinFunctionReference(name, CreateMathFloorBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.MathCeil => LowerQualifiedBuiltinFunctionReference(name, CreateMathCeilBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.MathRound => LowerQualifiedBuiltinFunctionReference(name, CreateMathRoundBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.MathTrunc => LowerQualifiedBuiltinFunctionReference(name, CreateMathTruncBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.MathFloorToInt => LowerQualifiedBuiltinFunctionReference(name, CreateMathFloorToIntBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.MathRoundToInt => LowerQualifiedBuiltinFunctionReference(name, CreateMathRoundToIntBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.MathTruncToInt => LowerQualifiedBuiltinFunctionReference(name, CreateMathTruncToIntBinding().S.Body),
            _ => null
        };
    }

    private (int, TypeRef)? ResolveProcessBuiltinMember(string name, BuiltinRegistry.BuiltinValueKind kind)
    {
        return kind switch
        {
            BuiltinRegistry.BuiltinValueKind.SpawnProcess => LowerQualifiedBuiltinFunctionReference(name, CreateSpawnProcessBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ProcessWriteStdin => LowerQualifiedBuiltinFunctionReference(name, CreateProcessWriteStdinBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ProcessReadStdoutLine => LowerQualifiedBuiltinFunctionReference(name, CreateProcessReadStdoutLineBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ProcessReadStderrLine => LowerQualifiedBuiltinFunctionReference(name, CreateProcessReadStderrLineBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ProcessWaitForExit => LowerQualifiedBuiltinFunctionReference(name, CreateProcessWaitForExitBinding().S.Body),
            BuiltinRegistry.BuiltinValueKind.ProcessKill => LowerQualifiedBuiltinFunctionReference(name, CreateProcessKillBinding().S.Body),
            _ => null
        };
    }

    private (int, TypeRef) LowerQualifiedBuiltinFunctionReference(string name, TypeRef type)
    {
        return (0, type);
    }

    private (int, TypeRef) LowerBareQualifiedBuiltinFunctionReference(string name, TypeRef type)
    {
        var temp = NewTemp();
        ReportDiagnostic(0, $"Intrinsic '{name}' must be called directly.");
        Emit(new IrInst.LoadConstInt(temp, 0));
        return (temp, type);
    }

    private (int, TypeRef) StdMemberNotFound(string module, string name)
    {
        return StdMemberNotFound(module, name, TextSpan.FromBounds(0, 1));
    }

    private (int, TypeRef) StdMemberNotFound(string module, string name, TextSpan span)
    {
        ReportDiagnostic(span, $"Unknown member '{name}' in module {module}.");
        return ReturnNeverWithDummyTemp();
    }

    /// <summary>
    /// Peels leading intra-module alias bindings (<c>let helper = Ashes_Mod_helper in ...</c>, which the
    /// import stitcher injects so a module body's unqualified references resolve) and substitutes those
    /// alias names with their stitched targets throughout the remaining expression. The result is a
    /// clean lambda that references top-level stitched names directly — which the reuse-specialization /
    /// inlining registries are keyed by — so stdlib functions become eligible for in-place reuse.
    /// Only used to build the registry copy; the original declaration value is left intact for normal
    /// lowering. Throws on an unhandled Expr shape so the caller can skip registration (never miscompile).
    /// </summary>
    private static Expr StripModuleAliasPrefix(
        Expr value,
        Action<Expr, Expr>? recordRebuiltBinder = null)
    {
        if (value is not Expr.Let { Value: Expr.Var })
        {
            return value;
        }

        var renames = new Dictionary<string, string>(StringComparer.Ordinal);
        Expr body = value;
        while (body is Expr.Let { Value: Expr.Var aliasTarget } aliasLet)
        {
            renames[aliasLet.Name] = aliasTarget.Name;
            body = aliasLet.Body;
        }

        return renames.Count == 0
            ? value
            : SubstituteVars(body, renames, recordRebuiltBinder);
    }
}
