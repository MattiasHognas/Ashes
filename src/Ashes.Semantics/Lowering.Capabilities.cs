using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // Capability diagnostic codes. Defined locally because the shared DiagnosticCodes table
    // lives in Ashes.Frontend.
    private const string UnhandledCapabilityCode = "ASH017";
    private const string CapabilityNotPermittedCode = "ASH018";
    private const string UnknownCapabilityCode = "ASH019";
    private const string InvalidHandlerCode = "ASH020";

    // Declared capabilities by name, plus their registration-order indices — the index selects the
    // capability's handler-evidence global and its snapshot slot inside every handler frame.
    private readonly Dictionary<string, CapabilitySymbol> _capabilitySymbols = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _capabilityIndices = new(StringComparer.Ordinal);

    // Unique suffix source for the labels of perform-site unhandled-guard blocks.
    private int _nextCapabilitySiteId;

    // First perform-site span per capability, giving the unhandled-capability diagnostic (ASH017) a
    // useful location to point at.
    private readonly Dictionary<string, TextSpan> _firstPerformSites = new(StringComparer.Ordinal);

    // The ambient capability row of the code currently being lowered: every operation performed and
    // every capability-performing call in a scope inserts its capabilities here. Each lambda body gets its own row
    // (the lambda's arrow row); the field holds the entry expression's row otherwise. Created
    // lazily because type-variable numbering starts with the program.
    private TypeRef? _ambientRow;

    private TypeRef AmbientRow => _ambientRow ??= NewTypeVar();

    // Built-in runtime capabilities are typing-only authority markers supplied by the runtime.
    // They have no operations, handlers, or evidence globals. Stop is the sole performable runtime
    // capability and is intercepted directly below.
    private const string ConsoleIoCapabilityName = "ConsoleIO";
    private const string FileReadCapabilityName = "FileRead";
    private const string FileWriteCapabilityName = "FileWrite";
    private const string ProcessSpawnCapabilityName = "ProcessSpawn";
    private const string ProcessExitCapabilityName = "ProcessExit";
    private const string TimeReadCapabilityName = "TimeRead";
    private const string EnvironmentReadCapabilityName = "EnvironmentRead";
    private const string EntropyCapabilityName = "Entropy";
    private const string UnsafeFfiCapabilityName = "UnsafeFfi";
    private const string NetListenCapabilityName = "NetListen";
    private const string NetConnectCapabilityName = "NetConnect";

    // Stop is the third built-in capability, and unlike the markers it is performable: it has one
    // operation, `Stop.stop(Unit)`, which requests graceful shutdown of the whole server through
    // the same path as the first SIGINT/SIGTERM (stop accepting, drain, lifecycle Ok(())). The
    // call is intercepted before handler/evidence dispatch — the runtime is the only provider, a
    // user handler cannot intercept it, and the operation must be called directly (it is not a
    // first-class operation value in v1).
    private const string StopCapabilityName = "Stop";

    // Deliberately NOT in _capabilitySymbols: CapabilityGlobalCount (evidence globals, the
    // live-posts guards around arena resets) keys off that dictionary, and marker capabilities
    // have no operations, handlers, or evidence — they exist purely in rows.
    private readonly Dictionary<string, CapabilitySymbol> _builtinRuntimeCapabilities = new(StringComparer.Ordinal);

    private CapabilitySymbol BuiltinRuntimeCapability(string name)
    {
        if (_builtinRuntimeCapabilities.TryGetValue(name, out var existing))
        {
            return existing;
        }

        var symbol = new CapabilitySymbol(
            name,
            [],
            new Dictionary<string, CapabilityOperationSymbol>(StringComparer.Ordinal),
            new CapabilityDecl(name, [], []));
        _builtinRuntimeCapabilities[name] = symbol;
        return symbol;
    }

    private static bool IsBuiltinRuntimeCapability(string name) =>
        string.Equals(name, ConsoleIoCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, FileReadCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, FileWriteCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, ProcessSpawnCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, ProcessExitCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, TimeReadCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, EnvironmentReadCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, EntropyCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, UnsafeFfiCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, NetListenCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, NetConnectCapabilityName, StringComparison.Ordinal)
        || string.Equals(name, StopCapabilityName, StringComparison.Ordinal);

    private (int, TypeRef) LowerBuiltinStopCall(List<Expr> args, TextSpan span)
    {
        if (args.Count != 1)
        {
            ReportDiagnostic(span, "Stop.stop expects exactly one Unit argument.", UnknownCapabilityCode);
        }

        foreach (var arg in args)
        {
            var (_, argType) = LowerExpr(arg);
            Unify(argType, _resolvedTypes["Unit"]);
        }

        RequireBuiltinCapability(StopCapabilityName, span);
        int target = NewTemp();
        Emit(new IrInst.RequestServerStop(target));
        return LowerSideEffectUnitResult();
    }

    /// <summary>Requires a built-in marker capability in the ambient row at an intrinsic call site.</summary>
    private void RequireBuiltinCapability(string name, TextSpan span)
    {
        var capability = new TypeRef.TCapability(BuiltinRuntimeCapability(name), []);
        SubsumeCalleeRow(new TypeRef.TRow([capability], null), span);
    }

    private TypeRef BuiltinCapabilityRow(string name) =>
        new TypeRef.TRow([new TypeRef.TCapability(BuiltinRuntimeCapability(name), [])], null);

    private TypeRef BuiltinCapabilityRow(IReadOnlyList<string> names) =>
        new TypeRef.TRow(
            names.Select(name => new TypeRef.TCapability(BuiltinRuntimeCapability(name), [])).ToList(),
            null);

    private TypeRef WithBuiltinCapability(TypeRef functionType, string name)
        => WithCapabilityRow(functionType, BuiltinCapabilityRow(name));

    private TypeRef WithCapabilityRow(TypeRef functionType, TypeRef row)
    {
        if (functionType is not TypeRef.TFun function)
        {
            throw new InvalidOperationException("A builtin capability row requires a function type.");
        }

        return function.Ret is TypeRef.TFun
            ? function with { Ret = WithCapabilityRow(function.Ret, row) }
            : function with { Row = row };
    }

    private TypeScheme BuiltinCapabilityScheme(
        IReadOnlyList<TypeVar> variables,
        TypeRef functionType,
        string name) => new(variables, WithBuiltinCapability(functionType, name));

    private void RegisterCapabilityDeclarations(IReadOnlyList<TopLevelItem> items)
    {
        foreach (var item in items.OfType<TopLevelItem.Capability>())
        {
            var decl = item.Decl;
            if (IsBuiltinRuntimeCapability(decl.Name))
            {
                ReportDiagnostic(GetSpan(decl), $"Capability name '{decl.Name}' is reserved for a built-in runtime capability.");
                continue;
            }

            if (_capabilitySymbols.ContainsKey(decl.Name))
            {
                ReportDiagnostic(GetSpan(decl), $"Duplicate capability name '{decl.Name}'.");
                continue;
            }

            var typeParameters = decl.TypeParameters
                .Select(tp => new TypeParameterSymbol(tp.Name))
                .ToList();

            var operations = new Dictionary<string, CapabilityOperationSymbol>(StringComparer.Ordinal);
            foreach (var operation in decl.Operations)
            {
                if (operations.ContainsKey(operation.Name))
                {
                    ReportDiagnostic(GetSpan(decl), $"Duplicate operation '{operation.Name}' in capability '{decl.Name}'.");
                    continue;
                }

                TypeRef? declaredSignature = null;
                TypeRef? inferredType = null;
                if (operation.Signature is not null)
                {
                    declaredSignature = ResolveAnnotationType(operation.Signature, typeParameters);
                }
                else if (typeParameters.Count > 0)
                {
                    // Without a signature there is nothing tying the operation's type to the
                    // capability's parameters, so a polymorphic operation must be annotated.
                    ReportDiagnostic(
                        GetSpan(decl),
                        $"Operation '{operation.Name}' of parameterized capability '{decl.Name}' requires an explicit signature.",
                        UnknownCapabilityCode);
                    inferredType = NewTypeVar();
                }
                else
                {
                    // Unsigned operation: one shared inference variable, unified across every
                    // perform-site (and, in Stage 2, every handler arm) in the compilation unit.
                    inferredType = NewTypeVar();
                }

                operations[operation.Name] = new CapabilityOperationSymbol(operation.Name, declaredSignature, inferredType);
            }

            _capabilitySymbols[decl.Name] = new CapabilitySymbol(decl.Name, typeParameters, operations, decl);
            _capabilityIndices[decl.Name] = _capabilityIndices.Count;
        }
    }

    // ---------------- Static providers (`provide`) ----------------

    private const string DuplicateProviderCode = "ASH026";
    private const string AmbiguousSatisfactionCode = "ASH027";

    /// <summary>A registered static provider: its capability, the concrete instance's type arguments, and each operation's implementation expression.</summary>
    private sealed record ProviderInfo(CapabilitySymbol Capability, IReadOnlyList<TypeRef> TypeArgs, IReadOnlyDictionary<string, Expr> Operations, TextSpan Span);

    // Providers keyed by concrete-instance key ("Clock", "Ord(Str)", ...).
    private readonly Dictionary<string, ProviderInfo> _providers = new(StringComparer.Ordinal);

    // Capabilities lexically handled by an enclosing `handle` at the current lowering point. A
    // capability operation resolves dynamically (handler evidence) when handled here, statically
    // (a matching provider) otherwise; both applicable is an ambiguity error (ASH027).
    private readonly HashSet<string> _lexicallyHandledCapabilities = new(StringComparer.Ordinal);

    private void RegisterProviderDeclarations(IReadOnlyList<TopLevelItem> items)
    {
        foreach (var item in items.OfType<TopLevelItem.Provide>())
        {
            var decl = item.Decl;
            var span = AstSpans.GetOrDefault(decl);
            span = span.Length == 0 ? TextSpan.FromBounds(span.Start, span.Start + 1) : span;

            if (!_capabilitySymbols.TryGetValue(decl.CapabilityName, out var capability))
            {
                ReportDiagnostic(span, $"'provide' refers to unknown capability '{decl.CapabilityName}'.", UnknownCapabilityCode);
                continue;
            }

            if (decl.TypeArgs.Count != capability.TypeParameters.Count)
            {
                ReportDiagnostic(span, $"Capability '{decl.CapabilityName}' expects {capability.TypeParameters.Count} type argument(s) but the provider supplies {decl.TypeArgs.Count}.", UnknownCapabilityCode);
                continue;
            }

            var typeArgs = decl.TypeArgs.Select(ResolveTypeExpr).ToList();
            var key = BuildProviderKey(decl.CapabilityName, typeArgs);

            // Operation-name validation: no duplicates, no unknown ops, all operations provided.
            var ops = new Dictionary<string, Expr>(StringComparer.Ordinal);
            foreach (var binding in decl.Bindings)
            {
                if (!capability.Operations.ContainsKey(binding.OperationName))
                {
                    ReportDiagnostic(span, $"Capability '{decl.CapabilityName}' has no operation '{binding.OperationName}'.", UnknownCapabilityCode);
                    continue;
                }

                if (!ops.TryAdd(binding.OperationName, binding.Implementation))
                {
                    ReportDiagnostic(span, $"Provider for '{key}' supplies operation '{binding.OperationName}' more than once.", DuplicateProviderCode);
                }
            }

            foreach (var opName in capability.Operations.Keys)
            {
                if (!ops.ContainsKey(opName))
                {
                    ReportDiagnostic(span, $"Provider for '{key}' is missing operation '{opName}'.", DuplicateProviderCode);
                }
            }

            if (_providers.ContainsKey(key))
            {
                ReportDiagnostic(span, $"Duplicate provider for '{key}'.", DuplicateProviderCode);
                continue;
            }

            _providers[key] = new ProviderInfo(capability, typeArgs, ops, span);
        }
    }

    /// <summary>The instance key for a capability applied to (pruned) type arguments, e.g. "Clock" or "Ord(Str)".</summary>
    private string BuildProviderKey(string capabilityName, IReadOnlyList<TypeRef> typeArgs)
    {
        return typeArgs.Count == 0
            ? capabilityName
            : $"{capabilityName}({string.Join(", ", typeArgs.Select(t => Pretty(Prune(t))))})";
    }

    /// <summary>
    /// The provider matching a capability instance, or null when the instance is abstract (a type
    /// argument is still a variable — a generic requirement, resolvable only by monomorphization,
    /// which is deferred) or no provider is registered.
    /// </summary>
    private ProviderInfo? ResolveProvider(CapabilitySymbol capability, IReadOnlyList<TypeRef> typeArgs)
    {
        var pruned = typeArgs.Select(Prune).ToList();
        if (pruned.Any(IsAbstractType))
        {
            return null;
        }

        return _providers.TryGetValue(BuildProviderKey(capability.Name, pruned), out var provider) ? provider : null;
    }

    private static bool IsAbstractType(TypeRef type) => type is TypeRef.TVar or TypeRef.TTypeParam;

    /// <summary>Whether any provider is registered for the capability of the given name (any instance).</summary>
    private bool HasAnyProvider(string capabilityName)
    {
        return _providers.Keys.Any(k => string.Equals(k, capabilityName, StringComparison.Ordinal) || k.StartsWith($"{capabilityName}(", StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether an expression syntactically calls an operation of a *parameterized* capability that has
    /// a provider — the signal that inlining the enclosing function at a concrete call site would let
    /// that operation resolve statically (capability monomorphization).
    /// </summary>
    private bool BodyPerformsProvidedParameterizedCapability(Expr expr)
    {
        var found = false;
        BodyPerformsProvidedParameterizedCapabilityVisit(expr, ref found);
        return found;
    }

    private void BodyPerformsProvidedParameterizedCapabilityVisit(object? node, ref bool found)
    {
        if (found || node is null or string)
        {
            return;
        }

        if (node is Expr.QualifiedVar qv
            && _capabilitySymbols.TryGetValue(qv.Module, out var cap)
            && cap.TypeParameters.Count > 0
            && cap.Operations.ContainsKey(qv.Name)
            && HasAnyProvider(qv.Module))
        {
            found = true;
            return;
        }

        // Walk records (Expr/Pattern/MatchCase) and their collections reflectively so every Expr
        // shape is covered by default, mirroring CountBinders.
        if (node is System.Runtime.CompilerServices.ITuple tuple)
        {
            for (int i = 0; i < tuple.Length && !found; i++)
            {
                BodyPerformsProvidedParameterizedCapabilityVisit(tuple[i], ref found);
            }

            return;
        }

        if (node is System.Collections.IEnumerable seq)
        {
            foreach (var item in seq)
            {
                BodyPerformsProvidedParameterizedCapabilityVisit(item, ref found);
                if (found)
                {
                    return;
                }
            }

            return;
        }

        if (node is not (Expr or Pattern or MatchCase or HandlerArm))
        {
            return;
        }

        BodyPerformsProvidedParameterizedCapabilityVisitProperties(node, ref found);
    }

    private void BodyPerformsProvidedParameterizedCapabilityVisitProperties(object node, ref bool found)
    {
        foreach (var prop in node.GetType().GetProperties())
        {
            if (found)
            {
                return;
            }

            if (prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var t = prop.PropertyType;
            if (typeof(Expr).IsAssignableFrom(t)
                || typeof(Pattern).IsAssignableFrom(t)
                || typeof(MatchCase).IsAssignableFrom(t)
                || typeof(HandlerArm).IsAssignableFrom(t)
                || (typeof(System.Collections.IEnumerable).IsAssignableFrom(t) && t != typeof(string)))
            {
                BodyPerformsProvidedParameterizedCapabilityVisit(prop.GetValue(node), ref found);
            }
        }
    }

    /// <summary>Number of declared capabilities: the backend materializes one handler-evidence global per capability.</summary>
    private int CapabilityGlobalCount => _capabilitySymbols.Count;

    /// <summary>
    /// Index of the pending-post register: one extra global (after the per-capability evidence slots)
    /// through which a one-shot resumptive arm hands its post-resume continuation closure back to
    /// the perform site. Invariant: 0 except between the arm's store and the perform site's
    /// consume-and-reset, so a tail-resumptive arm pushes nothing.
    /// </summary>
    private int PostRegisterIndex => CapabilityGlobalCount;

    // Counts the reference-counted posts lowered so far; a handle whose arms lowered one releases
    // each post its fold has run.
    private int _referenceCountedPostCount;

    /// <summary>
    /// Index of the live-posts counter global: the number of collected post-resume continuations
    /// not yet folded by their handle. While it is non-zero, every arena restore/reclaim is
    /// skipped — a pending post (and everything it captures) lives in arena allocations that must
    /// survive until the handle folds it. Data a post references always predates its push, so any
    /// window with no push during it stays safe to reclaim.
    /// </summary>
    private int LivePostsIndex => CapabilityGlobalCount + 1;

    /// <summary>
    /// Internal-only AST node produced by the one-shot arm rewrite. Evaluates <see cref="Value"/>
    /// (the resume argument, returned to the perform site), then creates <see cref="PostLambda"/>
    /// (the arm's work after resume, as a function of the handle's result) and stores it in the
    /// pending-post register for the perform site to collect. Only ever created inside a
    /// synthesized handler arm, so no generic expression walker encounters it.
    /// </summary>
    internal sealed record CapabilityPostExpr(Expr Value, Expr PostLambda, TypeRef HandleResultType) : Expr;

    /// <summary>
    /// Begins a live-posts guard around an arena restore/copy-out/reclaim block: emits a check
    /// that jumps past the block when any post-resume continuation is pending. A post an arm
    /// has stored in the pending-post register but its perform site has not yet counted is pending
    /// too: a `let` scoped over the arm's one-shot `resume` closes before the arm returns. Returns
    /// the skip label to place after the block, or null (emitting nothing) when the program declares
    /// no capabilities and the guard is unnecessary.
    /// </summary>
    private string? BeginLivePostsGuard()
    {
        if (CapabilityGlobalCount == 0)
        {
            return null;
        }

        int counterTemp = NewTemp();
        Emit(new IrInst.LoadCapabilityHandler(counterTemp, LivePostsIndex));
        int guardedTemp = counterTemp;
        if (RuleSwitches.PENDINGPOSTGUARD)
        {
            int pendingTemp = NewTemp();
            Emit(new IrInst.LoadCapabilityHandler(pendingTemp, PostRegisterIndex));
            guardedTemp = NewTemp();
            Emit(new IrInst.OrInt(guardedTemp, counterTemp, pendingTemp));
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int isZeroTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(isZeroTemp, guardedTemp, zeroTemp));
        string skipLabel = $"live_posts_skip_{_nextCapabilitySiteId++}";
        Emit(new IrInst.JumpIfFalse(isZeroTemp, skipLabel));
        return skipLabel;
    }

    private void EndLivePostsGuard(string? skipLabel)
    {
        if (skipLabel is not null)
        {
            Emit(new IrInst.Label(skipLabel));
        }
    }

    // Rewinds a call's arena window unless a one-shot post is pending: a perform inside the window
    // pushes its post cell and closure into the window's allocations, which must survive until the
    // handle folds them. The paired reclaim is guarded the same way, and the result normalization
    // between the two runs either way, since it copies into reference-counted storage.
    private void EmitPostGuardedArenaRestore(int cursorSlot, int endSlot, int preRestoreEndSlot)
    {
        string? skipLabel = CallResultPostGuardEnabled ? BeginLivePostsGuard() : null;
        Emit(new IrInst.RestoreArenaState(cursorSlot, endSlot, preRestoreEndSlot));
        EndLivePostsGuard(skipLabel);
    }

    private void EmitPostGuardedArenaReclaim(int endSlot, int preRestoreEndSlot)
    {
        string? skipLabel = CallResultPostGuardEnabled ? BeginLivePostsGuard() : null;
        Emit(new IrInst.ReclaimArenaChunks(endSlot, preRestoreEndSlot));
        EndLivePostsGuard(skipLabel);
    }

    private static bool CallResultPostGuardEnabled
        => RuleSwitches.CALLRESULTPOSTGUARD;

    /// <summary>Emits `counter := counter + delta` on the live-posts global.</summary>
    private void EmitLivePostsAdjust(long delta)
    {
        int counterTemp = NewTemp();
        Emit(new IrInst.LoadCapabilityHandler(counterTemp, LivePostsIndex));
        int deltaTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(deltaTemp, delta));
        int adjustedTemp = NewTemp();
        Emit(new IrInst.AddInt(adjustedTemp, counterTemp, deltaTemp));
        Emit(new IrInst.StoreCapabilityHandler(LivePostsIndex, adjustedTemp));
    }

    /// <summary>
    /// Lowers the internal one-shot arm node: evaluate the resume argument first (it may itself
    /// perform), then create the post-resume continuation closure and hand it to the perform site
    /// through the pending-post register.
    /// </summary>
    private (int, TypeRef) LowerCapabilityPost(
        CapabilityPostExpr post,
        LoweredValueRequest request)
    {
        var (valueTemp, valueType) = LowerExpr(post.Value, request);
        if (_handleOwnsPosts)
        {
            RequestPostClosureCaptureAdmissions(post.PostLambda);
        }

        LoweredValueRequest postRequest = PostLambdaRequest(post.PostLambda);
        if (postRequest.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure))
        {
            _referenceCountedPostCount++;
        }

        KeepValuesReadByArenaPost(post, postRequest.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure));
        bool enclosingOwnedPostLambda = _loweringOwnedPostLambda;
        _loweringOwnedPostLambda = _handleOwnsPosts;
        (int postTemp, TypeRef postType) = LowerExpr(post.PostLambda, postRequest);
        _loweringOwnedPostLambda = enclosingOwnedPostLambda;

        // The post runs after its handle exits, transforming the handle's result: R -> R. Its
        // capabilities belong to the enclosing context (the ambient row the arm is lowered under).
        if (Prune(postType) is TypeRef.TFun postFun)
        {
            Unify(postFun.Arg, post.HandleResultType);
            Unify(postFun.Ret, post.HandleResultType);
            SubsumeCalleeRow(postFun.Row, GetSpan(post.PostLambda));
        }

        if (_handleOwnsPosts)
        {
            postTemp = EmitOwnedPost(postTemp, postRequest.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure));
        }

        Emit(new IrInst.StoreCapabilityHandler(PostRegisterIndex, postTemp));
        return (valueTemp, valueType);
    }

    // A post runs at the fold, after the arm's `let` prefix has released its owners, so a post
    // capturing a reference-counted owner of that prefix is a reference-counted closure whose
    // environment takes the owner over; the fold releases the post once it has run.
    private LoweredValueRequest PostLambdaRequest(Expr postLambda)
        => LoweredValueRequest.None.AddRuntime(
            AllowsAsyncIndependentRcPlacement
                && ClosureCapturesRuntimeManagedHeapValue(postLambda)
                && IsRuntimeRcCopyClosureProducer(postLambda, escapes: true),
            LoweredValueRuntimeRepresentation.Closure);

    /// <summary>The operation's slot index inside a handler frame for its capability (declaration order).</summary>
    private static int OperationDeclIndex(CapabilitySymbol capability, string opName)
    {
        for (int i = 0; i < capability.DeclaringSyntax.Operations.Count; i++)
        {
            if (string.Equals(capability.DeclaringSyntax.Operations[i].Name, opName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static TextSpan GetSpan(CapabilityDecl capabilityDecl)
    {
        var span = AstSpans.GetOrDefault(capabilityDecl);
        return span.Length == 0 ? TextSpan.FromBounds(span.Start, span.Start + 1) : span;
    }

    // ---------------- Row normalization and unification ----------------

    /// <summary>
    /// Normalizes a row to its concrete capabilities (deduped by capability name, unifying the type
    /// arguments of duplicates) plus the open tail variable, or null when closed. A null row is
    /// the pure closed empty row.
    /// </summary>
    private (List<TypeRef.TCapability> Capabilities, TypeRef.TVar? Tail) NormalizeRow(TypeRef? row)
    {
        var capabilities = new List<TypeRef.TCapability>();
        TypeRef.TVar? tail = null;

        void Add(TypeRef.TCapability capability)
        {
            foreach (var existing in capabilities)
            {
                if (string.Equals(existing.Symbol.Name, capability.Symbol.Name, StringComparison.Ordinal))
                {
                    // A row contains at most one instance of a capability; a second mention unifies
                    // the instances' type arguments.
                    for (int i = 0; i < Math.Min(existing.Args.Count, capability.Args.Count); i++)
                    {
                        Unify(existing.Args[i], capability.Args[i]);
                    }

                    return;
                }
            }

            capabilities.Add(capability);
        }

        void Walk(TypeRef? r)
        {
            if (r is null)
            {
                return;
            }

            switch (Prune(r))
            {
                case TypeRef.TRow tr:
                    foreach (var capability in tr.Capabilities)
                    {
                        Add(capability);
                    }

                    Walk(tr.Tail);
                    return;
                case TypeRef.TVar v:
                    tail = v;
                    return;
                default:
                    // Ill-kinded tail (never produced by construction); unification reports the
                    // mismatch elsewhere.
                    return;
            }
        }

        Walk(row);
        return (capabilities, tail);
    }

    /// <summary>
    /// Row unification: capabilities present on both sides unify their type arguments; capabilities present
    /// on one side only must be absorbed by the other side's tail variable (a closed side that is
    /// missing a capability is an error). Open tails are re-linked through a shared fresh tail.
    /// </summary>
    private void UnifyRows(TypeRef? a, TypeRef? b)
    {
        var (capabilitiesA, tailA) = NormalizeRow(a);
        var (capabilitiesB, tailB) = NormalizeRow(b);

        var onlyA = UnifyRowsMatchAndCollectSurplus(capabilitiesA, capabilitiesB);
        var onlyB = capabilitiesB
            .Where(capabilityB => !capabilitiesA.Any(capabilityA => string.Equals(capabilityA.Symbol.Name, capabilityB.Symbol.Name, StringComparison.Ordinal)))
            .ToList();

        if (onlyA.Count == 0 && onlyB.Count == 0)
        {
            UnifyRowsCloseEqualCapabilityTails(tailA, tailB);
            return;
        }

        if (onlyB.Count > 0 && tailA is null)
        {
            ReportRowMissingCapabilities(onlyB, capabilitiesA);
            return;
        }

        if (onlyA.Count > 0 && tailB is null)
        {
            ReportRowMissingCapabilities(onlyA, capabilitiesB);
            return;
        }

        if (tailA is not null && tailB is not null && tailA.Id == tailB.Id)
        {
            // One tail cannot absorb different capability sets on both sides.
            ReportRowMissingCapabilities(onlyA.Concat(onlyB).ToList(), []);
            return;
        }

        UnifyRowsAbsorbSurplusIntoTails(onlyA, onlyB, tailA, tailB);
    }

    // Unifies the type arguments of capabilities present on both sides and returns the capabilities
    // present only on side A.
    private List<TypeRef.TCapability> UnifyRowsMatchAndCollectSurplus(List<TypeRef.TCapability> capabilitiesA, List<TypeRef.TCapability> capabilitiesB)
    {
        var onlyA = new List<TypeRef.TCapability>();
        foreach (var capabilityA in capabilitiesA)
        {
            TypeRef.TCapability? match = null;
            foreach (var capabilityB in capabilitiesB)
            {
                if (string.Equals(capabilityA.Symbol.Name, capabilityB.Symbol.Name, StringComparison.Ordinal))
                {
                    match = capabilityB;
                    break;
                }
            }

            if (match is null)
            {
                onlyA.Add(capabilityA);
            }
            else
            {
                for (int i = 0; i < Math.Min(capabilityA.Args.Count, match.Args.Count); i++)
                {
                    Unify(capabilityA.Args[i], match.Args[i]);
                }
            }
        }

        return onlyA;
    }

    // Both sides carry the same capability set: link the open tails together (or close a lone tail).
    private void UnifyRowsCloseEqualCapabilityTails(TypeRef.TVar? tailA, TypeRef.TVar? tailB)
    {
        if (tailA is not null && tailB is not null)
        {
            if (tailA.Id != tailB.Id)
            {
                Unify(tailA, tailB);
            }
        }
        else if (tailA is not null)
        {
            Unify(tailA, new TypeRef.TRow([], null));
        }
        else if (tailB is not null)
        {
            Unify(tailB, new TypeRef.TRow([], null));
        }
    }

    // Absorb each side's surplus into the other side's tail, sharing one fresh tail when both
    // rows are open so the result stays a single open row.
    private void UnifyRowsAbsorbSurplusIntoTails(List<TypeRef.TCapability> onlyA, List<TypeRef.TCapability> onlyB, TypeRef.TVar? tailA, TypeRef.TVar? tailB)
    {
        var sharedTail = tailA is not null && tailB is not null ? NewTypeVar() : null;
        if (tailA is not null && onlyB.Count > 0)
        {
            Unify(tailA, new TypeRef.TRow(onlyB, tailB is null ? null : sharedTail));
        }
        else if (tailA is not null && tailB is not null)
        {
            Unify(tailA, sharedTail!);
        }

        if (tailB is not null && onlyA.Count > 0)
        {
            Unify(tailB, new TypeRef.TRow(onlyA, tailA is null ? null : sharedTail));
        }
        else if (tailB is not null && tailA is not null && onlyB.Count == 0)
        {
            Unify(tailB, sharedTail!);
        }
    }

    private void ReportRowMissingCapabilities(List<TypeRef.TCapability> missing, List<TypeRef.TCapability> closedRowCapabilities)
    {
        var names = string.Join(", ", missing.Select(PrettyCapability).OrderBy(n => n, StringComparer.Ordinal));
        var row = string.Join(", ", closedRowCapabilities.Select(PrettyCapability).OrderBy(n => n, StringComparer.Ordinal));
        var plural = missing.Count == 1 ? $"Capability '{names}' is" : $"Capabilities '{names}' are";
        ReportDiagnostic(0, $"{plural} not permitted by the closed row needs {{{row}}}.", CapabilityNotPermittedCode);
    }

    private string PrettyCapability(TypeRef.TCapability capability)
    {
        return capability.Args.Count == 0
            ? capability.Symbol.Name
            : $"{capability.Symbol.Name}({string.Join(", ", capability.Args.Select(Pretty))})";
    }

    // ---------------- Ambient-row plumbing ----------------

    /// <summary>
    /// Records that calling a function with row <paramref name="calleeRow"/> performs that row's
    /// capabilities in the current context. An open (inferred) callee row is unified with the ambient
    /// row; a closed (annotated) row only requires its capabilities to be present — calling a
    /// <c>uses {Prices}</c> function from a <c>{Prices, Clock}</c> context is fine.
    /// </summary>
    private void SubsumeCalleeRow(TypeRef? calleeRow, TextSpan span)
    {
        if (calleeRow is null)
        {
            return;
        }

        var (capabilities, tail) = NormalizeRow(calleeRow);
        if (capabilities.Count == 0 && tail is null)
        {
            return;
        }

        foreach (var capability in capabilities)
        {
            RecordPerformSite(capability, span);
        }

        if (tail is not null)
        {
            UnifyRows(calleeRow, AmbientRow);
        }
        else
        {
            RequireCapabilitiesInAmbient(capabilities);
        }
    }

    /// <summary>Requires the ambient row to include the given capabilities, extending its tail as needed.</summary>
    private void RequireCapabilitiesInAmbient(List<TypeRef.TCapability> capabilities)
    {
        if (capabilities.Count == 0)
        {
            return;
        }

        UnifyRows(new TypeRef.TRow(capabilities, NewTypeVar()), AmbientRow);
    }

    private void RecordPerformSite(TypeRef.TCapability capability, TextSpan span)
    {
        if (span.Length > 0 && !_firstPerformSites.ContainsKey(capability.Symbol.Name))
        {
            _firstPerformSites[capability.Symbol.Name] = span;
        }
    }

    /// <summary>
    /// The end-of-program unhandled-capability check (ASH017): after lowering, any concrete capability
    /// left in the entry expression's row has no handler discharging it.
    /// </summary>
    private void CheckUnhandledCapabilities()
    {
        if (_ambientRow is null)
        {
            return;
        }

        var (capabilities, _) = NormalizeRow(_ambientRow);
        foreach (var capability in capabilities.OrderBy(e => e.Symbol.Name, StringComparer.Ordinal))
        {
            if (IsBuiltinRuntimeCapability(capability.Symbol.Name))
            {
                continue;
            }

            var span = _firstPerformSites.TryGetValue(capability.Symbol.Name, out var performSite)
                ? performSite
                : default;

            // A provider exists but the requirement survived to the top level: the operation is used
            // at a generic instance the compiler could not monomorphize — inside a *recursive* or a
            // *higher-order* generic function (a capability op in a closure passed to another
            // function). Point at that, rather than the plain "no handler or provider".
            if (HasAnyProvider(capability.Symbol.Name))
            {
                ReportDiagnostic(span, $"Capability '{capability.Symbol.Name}' is used at a generic type here. Annotate the enclosing function with an explicit `needs {{{capability.Symbol.Name}(...)}}` row so it can receive the capability, or call it at a concrete type / install a handler.", CapabilityNotPermittedCode);
                continue;
            }

            ReportDiagnostic(span, $"Unsatisfied capability '{capability.Symbol.Name}': no handler or provider satisfies it.", UnhandledCapabilityCode);
        }
    }

    // ---------------- Perform / operation calls / handle ----------------

    private (int, TypeRef) LowerPerform(
        Expr.Perform perform,
        LoweredValueRequest request)
    {
        // `perform` is an optional no-op marker; it must wrap a capability operation call.
        var collectedArgs = new List<Expr>();
        var rootExpr = CollectCallArgs(perform.Operation, collectedArgs);
        if (rootExpr is Expr.QualifiedVar stopQv
            && string.Equals(stopQv.Module, StopCapabilityName, StringComparison.Ordinal)
            && string.Equals(stopQv.Name, "stop", StringComparison.Ordinal)
            && collectedArgs.Count > 0)
        {
            return LowerBuiltinStopCall(collectedArgs, GetSpan(stopQv));
        }

        if (rootExpr is Expr.QualifiedVar qv
            && _capabilitySymbols.TryGetValue(qv.Module, out var capabilitySym)
            && collectedArgs.Count > 0)
        {
            return LowerCapabilityOperationCall(capabilitySym, qv, collectedArgs);
        }

        ReportDiagnostic(GetSpan(perform), "'perform' must be applied to a capability operation call.", UnknownCapabilityCode);
        return LowerExpr(perform.Operation, request).AsPair();
    }

    private (int, TypeRef) LowerCapabilityOperationCall(CapabilitySymbol capabilitySym, Expr.QualifiedVar qv, List<Expr> args)
    {
        var span = GetSpan(qv);
        if (!capabilitySym.Operations.TryGetValue(qv.Name, out var operation))
        {
            ReportDiagnostic(span, $"Capability '{capabilitySym.Name}' has no operation '{qv.Name}'.", UnknownCapabilityCode);
            foreach (var arg in args)
            {
                LowerExpr(arg);
            }

            return ReturnNeverWithDummyTemp();
        }

        // Instantiate the operation's type. A declared signature replaces the capability's type
        // parameters with fresh variables shared with the row entry, so `State(a)` ties
        // `get : Unit -> a` to the `State(a)` instance in the row. An unsigned operation uses its
        // shared inference variable (monomorphic within the compilation unit).
        var capabilityArgs = capabilitySym.TypeParameters.Select(_ => NewTypeVar()).ToList();
        var opType = operation.DeclaredSignature is not null
            ? InstantiateCapabilitySignature(operation.DeclaredSignature, capabilitySym.TypeParameters, capabilityArgs)
            : operation.InferredType!;

        RecordHoverType(span, $"{capabilitySym.Name}.{qv.Name}", opType);

        var argTemps = new List<int>(args.Count);
        var currentType = opType;
        if (LowerCapabilityOperationCallApplyArgs(capabilitySym, qv, args, span, argTemps, ref currentType) is { } earlyResult)
        {
            return earlyResult;
        }

        return LowerCapabilityOperationCallDispatch(capabilitySym, qv, span, capabilityArgs, argTemps, currentType);
    }

    /// <summary>
    /// Types the application like an ordinary curried call chain, collecting argument temps into
    /// <paramref name="argTemps"/> and advancing <paramref name="currentType"/>. Returns a non-null
    /// early result when an argument's type forces bailing out, null to continue.
    /// </summary>
    private (int, TypeRef)? LowerCapabilityOperationCallApplyArgs(CapabilitySymbol capabilitySym, Expr.QualifiedVar qv,
        List<Expr> args, TextSpan span, List<int> argTemps, ref TypeRef currentType)
    {
        for (int i = 0; i < args.Count; i++)
        {
            var (argTemp, argType) = LowerExpr(args[i]);
            argTemps.Add(argTemp);
            currentType = Prune(currentType);
            if (currentType is TypeRef.TNever)
            {
                return ReturnNeverWithDummyTemp();
            }

            if (currentType is TypeRef.TVar)
            {
                Unify(currentType, new TypeRef.TFun(NewTypeVar(), NewTypeVar()));
                currentType = Prune(currentType);
            }

            if (currentType is not TypeRef.TFun funType)
            {
                ReportDiagnostic(span, $"Operation '{capabilitySym.Name}.{qv.Name}' expects {i} argument(s) but got {args.Count}.");
                return ReturnNeverWithDummyTemp();
            }

            using (PushDiagnosticContext($"in argument #{i + 1} of operation '{capabilitySym.Name}.{qv.Name}'"))
            {
                Unify(funType.Arg, argType);
            }

            currentType = Prune(funType.Ret);
        }

        return null;
    }

    // Decide how the requirement is satisfied now that the instance's type arguments are pinned:
    //  - lexically handled by an enclosing `handle`  -> dynamic evidence path (row-tracked)
    //  - a matching static provider, not handled     -> direct call to the provider's impl
    //  - both                                         -> ambiguity error (ASH027)
    //  - neither / abstract instance                 -> dynamic path; residual row -> ASH017
    private (int, TypeRef) LowerCapabilityOperationCallDispatch(CapabilitySymbol capabilitySym, Expr.QualifiedVar qv,
        TextSpan span, List<TypeRef> capabilityArgs, List<int> argTemps, TypeRef currentType)
    {
        bool handled = _lexicallyHandledCapabilities.Contains(capabilitySym.Name);
        var provider = ResolveProvider(capabilitySym, capabilityArgs);

        if (handled && provider is not null)
        {
            ReportDiagnostic(span, $"Capability '{capabilitySym.Name}' is satisfied both by a provider and by an enclosing handler. Choose one.", AmbiguousSatisfactionCode);
        }

        if (provider is not null && !handled)
        {
            int staticResult = EmitStaticProviderCall(provider, qv.Name, argTemps, Prune(currentType));
            return (staticResult, currentType);
        }

        // An abstract instance (a type variable) can't resolve to a provider here. When this call is
        // inside a capability-generic function, the enclosing function is inlined at each concrete
        // call site (capability monomorphization), and this eager lowering is the dead dynamic
        // fallback — it stays correct (a handler still satisfies it) and the inlined copies resolve
        // statically. So fall through to the dynamic path rather than erroring.

        // Dynamic satisfaction: record the requirement in the ambient row so a handler discharges
        // it (or the top-level unsatisfied check reports it), and emit the evidence-based perform.
        var capabilityInstance = new TypeRef.TCapability(capabilitySym, capabilityArgs);
        RecordPerformSite(capabilityInstance, span);
        using (PushDiagnosticSpan(span))
        {
            RequireCapabilitiesInAmbient([capabilityInstance]);
        }

        int resultTemp = EmitPerform(capabilitySym, qv.Name, argTemps, Prune(currentType));
        return (resultTemp, currentType);
    }

    /// <summary>
    /// Emits a static provider resolution: lowers the provider's operation implementation (a normal
    /// expression, e.g. <c>Ashes.Text.compare</c> or a lambda), unifies it against the operation's
    /// instantiated signature (so a wrong-typed implementation is a type error), and applies the
    /// operation's arguments as an ordinary curried call. No handler evidence is involved.
    /// </summary>
    private int EmitStaticProviderCall(ProviderInfo provider, string opName, List<int> argTemps, TypeRef resultType)
    {
        (int implTemp, TypeRef implType, TypeRef? expected) =
            LowerProviderOperationImplementation(provider, opName);
        if (expected is not null)
        {
            using (PushDiagnosticContext($"in provider '{BuildProviderKey(provider.Capability.Name, provider.TypeArgs)}' operation '{opName}'"))
            {
                Unify(implType, expected);
            }
        }

        return ApplyCapabilityCallArguments(implTemp, argTemps, resultType, StaticProviderArenaResultEnabled);
    }

    // Applies a capability call's real arguments and decides its result. A result of the contract's
    // types is taken over from the call's window like a dictionary call's; any other result is kept
    // as an arena value nothing releases, so a string, or a result an arena copy can hold, is asked
    // for as an arena copy, which the callee writes before releasing its own.
    private int ApplyCapabilityCallArguments(int applied, List<int> argTemps, TypeRef resultType, bool enabled)
    {
        bool decides = enabled && argTemps.Count > 0 && GeneralRcEnabled && !_inCoroutineBody;
        DictionaryCallWindow window = decides ? OpenDictionaryCallWindow(resultType) : new DictionaryCallWindow(-1, -1);
        bool requestsArenaResult = decides
            && window.CursorSlot < 0
            && (Prune(resultType) is TypeRef.TStr || DictionaryChainRequestsArenaResult(resultType));
        for (int i = 0; i < argTemps.Count; i++)
        {
            int callTarget = NewTemp();
            if (requestsArenaResult && i == argTemps.Count - 1)
            {
                EmitClosureCall(callTarget, applied, argTemps[i], borrowsArgument: false, requestsArenaResult: true);
            }
            else
            {
                Emit(new IrInst.CallClosure(callTarget, applied, argTemps[i]));
            }

            applied = callTarget;
        }

        return window.CursorSlot >= 0
            ? LowerGeneralRcCallResult(window.CursorSlot, window.EndSlot, applied, resultType, calleeReturnsOwned: false)
            : applied;
    }

    private static bool StaticProviderArenaResultEnabled
        => RuleSwitches.PROVIDERARENARESULT;

    private (int Temp, TypeRef Type, TypeRef? Expected) LowerProviderOperationImplementation(
        ProviderInfo provider,
        string opName)
    {
        Expr implementation = provider.Operations[opName];
        CapabilityOperationSymbol operation = provider.Capability.Operations[opName];
        TypeRef? expected = operation.DeclaredSignature is null
            ? null
            : InstantiateCapabilitySignature(
                operation.DeclaredSignature,
                provider.Capability.TypeParameters,
                provider.TypeArgs);
        IReadOnlyList<TypeRef>? savedTypes = _annotationParamTypes;
        int savedCursor = _annotationParamCursor;
        if (expected is not null && implementation is Expr.Lambda lambda)
        {
            _annotationParamTypes = PeelAnnotationParamTypes(expected, CountLambdaChain(lambda));
            _annotationParamCursor = 0;
        }
        try
        {
            (int temp, TypeRef type) = LowerExpr(implementation).AsPair();
            return (temp, type, expected);
        }
        finally
        {
            _annotationParamTypes = savedTypes;
            _annotationParamCursor = savedCursor;
        }
    }

    /// <summary>
    /// Emits the runtime for a perform site: load the capability's innermost handler frame, swap every
    /// handler-evidence global to the frame's snapshot (the arm runs under the evidence in scope at
    /// its handler's installation, with the handler itself removed), call the arm closure with the
    /// operation's arguments, restore the globals, and take ownership of the arm's result (see
    /// <see cref="PlanPerformResultOwnership"/>). Typing makes an absent handler unreachable;
    /// a guard panics with a clear message rather than dereferencing null if that invariant is ever
    /// broken.
    /// </summary>
    private int EmitPerform(CapabilitySymbol capabilitySym, string opName, List<int> argTemps, TypeRef resultType)
    {
        int capabilityIndex = _capabilityIndices[capabilitySym.Name];
        int opIndex = OperationDeclIndex(capabilitySym, opName);
        int globalCount = CapabilityGlobalCount;
        int siteId = _nextCapabilitySiteId++;
        string unhandledLabel = $"capability_unhandled_{siteId}";
        string doneLabel = $"capability_done_{siteId}";

        int frameTemp = NewTemp();
        Emit(new IrInst.LoadCapabilityHandler(frameTemp, capabilityIndex));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int installedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(installedTemp, frameTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(installedTemp, unhandledLabel));

        var savedTemps = EmitPerformSwapToFrameEvidence(frameTemp, globalCount);

        int closureTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(closureTemp, frameTemp, (globalCount + 1 + opIndex) * 8));
        PerformResultPlan resultPlan = PlanPerformResultOwnership(resultType);
        (int armResultTemp, int returnsRuntimeManagedFlagTemp) = EmitPerformCallArm(closureTemp, argTemps, resultPlan);

        // Store into a dedicated result temp before restoring, so the value read after the join
        // label is the arm's result regardless of the argument count.
        for (int k = 0; k < globalCount; k++)
        {
            Emit(new IrInst.StoreCapabilityHandler(k, savedTemps[k]));
        }

        EmitPerformCollectPost(frameTemp, globalCount, siteId);

        int resultTemp = NewTemp();
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, armResultTemp));
        if (resultPlan.Ownership == PerformResultOwnership.Adopt)
        {
            EmitPerformAdoptResult(armResultTemp, returnsRuntimeManagedFlagTemp, resultSlot, resultPlan, siteId, doneLabel);
        }

        Emit(new IrInst.Jump(doneLabel));

        Emit(new IrInst.Label(unhandledLabel));
        var panicLabelStr = InternString($"Unhandled capability operation '{capabilitySym.Name}.{opName}'.");
        int panicMsgTemp = NewTemp();
        Emit(new IrInst.LoadConstStr(panicMsgTemp, panicLabelStr));
        Emit(new IrInst.PanicStr(panicMsgTemp));

        Emit(new IrInst.Label(doneLabel));
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        ReleaseFreshArgumentsOfPerform(argTemps, resultTemp, resultType, resultPlan.Ownership == PerformResultOwnership.Adopt);
        if (resultPlan.Ownership == PerformResultOwnership.Adopt)
        {
            MarkRuntimeManagedTemp(resultTemp, LoweredTempOwnershipReason.UnknownCallResult, type: resultType);
        }

        return resultTemp;
    }

    private enum PerformResultOwnership
    {
        Unchanged,
        Adopt,
        ArenaResult,
    }

    private readonly record struct PerformResultPlan(
        PerformResultOwnership Ownership,
        CopyOutKind CopyOutKind,
        int CopySize,
        IrInst.ListHeadCopyKind ListHeadCopy);

    /// <summary>
    /// Decides how a perform site takes the arm's result. A result with a resolved shallow or list
    /// copy-out layout is adopted: the site reads the arm closure's result-ownership bit at the
    /// saturating call, keeps a reference-counted result as newly produced, and normalizes an arena
    /// result into a reference-counted copy, so it owns a reference-counted value on both branches.
    /// A result whose layout is still unresolved is requested in the arena through bit 1 of the
    /// ownership word, so the arm copies a reference-counted result out and releases the original;
    /// a function that may execute inside a coroutine requests the same for a copyable result,
    /// since its placement cannot own the reference. Copy types, closures, and resources pass
    /// through unchanged.
    /// </summary>
    private PerformResultPlan PlanPerformResultOwnership(TypeRef resultType)
    {
        CopyOutKind copyOutKind = GetCallCopyOutKind(
            resultType,
            out int copySize,
            out IrInst.ListHeadCopyKind listHeadCopy);
        PerformResultOwnership ownership;
        if (copyOutKind is CopyOutKind.Shallow or CopyOutKind.List)
        {
            ownership = AllowsAsyncIndependentRcPlacement
                ? PerformResultOwnership.Adopt
                : PerformResultOwnership.ArenaResult;
        }
        else
        {
            // A CopyOutKind.None result (a pointer-bearing ADT/tuple/record, not safely a flat
            // memcpy) can still be genuinely RC-managed when the arm's own construction placed it
            // there — but unlike Shallow/List there is no defined "copy this shape out of
            // the arena" fallback to Adopt through, so request the arena form instead: the arm's own
            // epilogue (LowerLambdaCoreNormalizeRequestedArenaResult) is a no-op whenever the result
            // was never RC to begin with (including every closure/resource CopyOutKind.None already
            // routed here), and a real deep-copy-and-release otherwise, so this is safe regardless of
            // what the specific arm actually produced.
            ownership = RequestsArenaResult(resultType) || AllowsAsyncIndependentRcPlacement
                ? PerformResultOwnership.ArenaResult
                : PerformResultOwnership.Unchanged;
        }

        return new PerformResultPlan(ownership, copyOutKind, copySize, listHeadCopy);
    }

    /// <summary>
    /// Applies the operation's arguments to the arm closure through the ordinary closure ABI and
    /// returns the saturating call's result temp. Only the saturating call produces the operation's
    /// result (the earlier calls of a curried operation return the next arm closure), so it alone
    /// reads the closure's result-ownership bit when the result is adopted, or passes the arena
    /// result request word when the arena form is requested; the returned flag temp is -1 otherwise.
    /// </summary>
    private (int ResultTemp, int ReturnsRuntimeManagedFlagTemp) EmitPerformCallArm(
        int closureTemp,
        List<int> argTemps,
        PerformResultPlan resultPlan)
    {
        int currentTemp = closureTemp;
        int returnsRuntimeManagedFlagTemp = -1;
        for (int i = 0; i < argTemps.Count; i++)
        {
            bool saturatingCall = i == argTemps.Count - 1;
            int ownershipWordTemp = -1;
            if (saturatingCall && resultPlan.Ownership == PerformResultOwnership.Adopt)
            {
                returnsRuntimeManagedFlagTemp = EmitClosureReturnsRuntimeManagedFlag(currentTemp);
            }
            else if (saturatingCall && resultPlan.Ownership == PerformResultOwnership.ArenaResult)
            {
                ownershipWordTemp = EmitArenaResultRequestWord(-1);
            }

            int callTarget = NewTemp();
            Emit(new IrInst.CallClosure(callTarget, currentTemp, argTemps[i], ownershipWordTemp));
            currentTemp = callTarget;
        }

        return (currentTemp, returnsRuntimeManagedFlagTemp);
    }

    /// <summary>
    /// Takes ownership of an adopted perform result: a reference-counted arm result is kept as
    /// newly produced, and an arena arm result is normalized into an independently owned
    /// reference-counted copy stored over it in <paramref name="resultSlot"/>. Both branches
    /// continue at <paramref name="doneLabel"/>.
    /// </summary>
    private void EmitPerformAdoptResult(
        int armResultTemp,
        int returnsRuntimeManagedFlagTemp,
        int resultSlot,
        PerformResultPlan resultPlan,
        int siteId,
        string doneLabel)
    {
        string copyLabel = $"capability_copy_arena_result_{siteId}";
        Emit(new IrInst.JumpIfFalse(returnsRuntimeManagedFlagTemp, copyLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copiedTemp = EmitRuntimeManagedResultCopyOut(
            armResultTemp,
            resultPlan.CopyOutKind,
            resultPlan.ListHeadCopy,
            resultPlan.CopySize);
        Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
    }

    /// <summary>Saves the current evidence and switches to the handler frame's snapshot. Returns the saved-evidence temps.</summary>
    private int[] EmitPerformSwapToFrameEvidence(int frameTemp, int globalCount)
    {
        var savedTemps = new int[globalCount];
        for (int k = 0; k < globalCount; k++)
        {
            savedTemps[k] = NewTemp();
            Emit(new IrInst.LoadCapabilityHandler(savedTemps[k], k));
        }

        for (int k = 0; k < globalCount; k++)
        {
            int snapshotTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(snapshotTemp, frameTemp, k * 8));
            Emit(new IrInst.StoreCapabilityHandler(k, snapshotTemp));
        }

        return savedTemps;
    }

    /// <summary>
    /// Collects a one-shot arm's post-resume continuation: consume-and-reset the pending-post
    /// register, and push a {closure, next} cell onto the handle's shared LIFO posts list
    /// (frame slot globalCount holds a pointer to the list head slot). Tail-resumptive arms
    /// never store the register, so this is a load-compare-skip for them.
    /// </summary>
    private void EmitPerformCollectPost(int frameTemp, int globalCount, int siteId)
    {
        int postTemp = NewTemp();
        Emit(new IrInst.LoadCapabilityHandler(postTemp, PostRegisterIndex));
        int postZeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(postZeroTemp, 0));
        Emit(new IrInst.StoreCapabilityHandler(PostRegisterIndex, postZeroTemp));
        int hasPostTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasPostTemp, postTemp, postZeroTemp));
        string noPostLabel = $"capability_no_post_{siteId}";
        Emit(new IrInst.JumpIfFalse(hasPostTemp, noPostLabel));
        int postsHeadPtrTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(postsHeadPtrTemp, frameTemp, globalCount * 8));
        if (_ownedPostsLowering)
        {
            // A reference-counted post sits in a reference-counted cell: nothing in the arena
            // holds it, so it leaves the live-posts counter, which only protects arena posts.
            string arenaPostLabel = $"capability_arena_post_{siteId}";
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, postTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, arenaPostLabel));
            EmitPushPostCell(postsHeadPtrTemp, postTemp, runtimeManaged: true);
            Emit(new IrInst.Jump(noPostLabel));
            Emit(new IrInst.Label(arenaPostLabel));
        }

        EmitPushPostCell(postsHeadPtrTemp, postTemp, runtimeManaged: false);
        EmitLivePostsAdjust(1);
        Emit(new IrInst.Label(noPostLabel));
    }

    /// <summary>Substitutes a capability's type parameters with fresh per-use variables in an operation signature.</summary>
    private TypeRef InstantiateCapabilitySignature(TypeRef signature, IReadOnlyList<TypeParameterSymbol> typeParameters, IReadOnlyList<TypeRef> freshArgs)
    {
        if (typeParameters.Count == 0)
        {
            return signature;
        }

        TypeRef Walk(TypeRef t)
        {
            t = Prune(t);
            switch (t)
            {
                case TypeRef.TTypeParam tp:
                    for (int i = 0; i < typeParameters.Count; i++)
                    {
                        if (string.Equals(typeParameters[i].Name, tp.Symbol.Name, StringComparison.Ordinal))
                        {
                            return freshArgs[i];
                        }
                    }

                    return t;
                case TypeRef.TFun f:
                    return new TypeRef.TFun(Walk(f.Arg), Walk(f.Ret)) { Row = f.Row is null ? null : Walk(f.Row) };
                case TypeRef.TList l:
                    return new TypeRef.TList(Walk(l.Element));
                case TypeRef.TTuple tuple:
                    return new TypeRef.TTuple(tuple.Elements.Select(Walk).ToList());
                case TypeRef.TNamedType n:
                    return new TypeRef.TNamedType(n.Symbol, n.TypeArgs.Select(Walk).ToList());
                case TypeRef.TPtr p:
                    return new TypeRef.TPtr(Walk(p.Pointee));
                case TypeRef.TRow row:
                    return new TypeRef.TRow(
                        row.Capabilities.Select(e => new TypeRef.TCapability(e.Symbol, e.Args.Select(Walk).ToList())).ToList(),
                        row.Tail is null ? null : Walk(row.Tail));
                case TypeRef.TCapability capability:
                    return new TypeRef.TCapability(capability.Symbol, capability.Args.Select(Walk).ToList());
                default:
                    return t;
            }
        }

        return Walk(signature);
    }

    // Nothing in a `handle` is in tail position, whatever the handle's own place is: its frames are
    // removed behind the body, and the return arm and the posts come after it. A self call of a loop
    // that is a body (`handle go(i - 1)(acc) with .. | return(v) -> v + 1000`) jumped to the loop's
    // start instead, with the handler installed and the arm left out (GRC_NO_HANDLEOUTSIDETAIL).
    private (int, TypeRef) LowerHandle(
        Expr.Handle handle,
        LoweredValueRequest request)
    {
        if (_tcoCtx is not { InTailPosition: true } tco
            || !RuleSwitches.HANDLEOUTSIDETAIL)
        {
            return LowerHandleInPlace(handle, request);
        }

        tco.InTailPosition = false;
        (int, TypeRef) lowered = LowerHandleInPlace(handle, request);
        tco.InTailPosition = true;
        return lowered;
    }

    private (int, TypeRef) LowerHandleInPlace(
        Expr.Handle handle,
        LoweredValueRequest request)
    {
        using var handleSpan = PushDiagnosticSpan(GetSpan(handle));

        // 1. Validate and group the arms.
        var opArms = new List<(CapabilitySymbol Capability, string OpName, HandlerArm Arm)>();
        bool malformed = LowerHandleCollectArms(handle, opArms, out var returnArm);

        // A handler discharges whole capabilities, so every operation of each handled capability needs an arm.
        var handledCapabilities = opArms.Select(x => x.Capability).Distinct().ToList();
        malformed |= LowerHandleCheckArmCompleteness(handle, handledCapabilities, opArms);

        if (malformed || handledCapabilities.Count == 0)
        {
            if (handledCapabilities.Count == 0 && !malformed)
            {
                ReportDiagnostic(GetSpan(handle), "A handler must have at least one operation arm.", InvalidHandlerCode);
            }

            return ReturnNeverWithDummyTemp();
        }

        // 2. One instance of each handled capability's type arguments, shared by the body's row entry
        // and every arm's operation signature (`handle ... with | State.get ...` handles State(a)
        // at one concrete-or-inferred `a`), plus the handle's result type — one-shot arms need it
        // before the body is lowered, since their post-resume continuations have type R -> R.
        var capabilityInstances = handledCapabilities.ToDictionary(
            e => e.Name,
            e => e.TypeParameters.Select(_ => NewTypeVar()).ToList(),
            StringComparer.Ordinal);
        var resultType = NewTypeVar();

        // 3. Lower the operation arms to closures (in the enclosing context: an arm belongs
        // lexically outside the handle and its capabilities flow to the enclosing row).
        int referenceCountedPostsBefore = _referenceCountedPostCount;
        bool ownsPosts = HandleOwnsPosts(handle);
        var armClosures = LowerHandleArmClosuresOwningPosts(handle, opArms, capabilityInstances, resultType, ownsPosts);
        bool armsMakeReferenceCountedPosts = _referenceCountedPostCount != referenceCountedPostsBefore;
        if (armClosures is null)
        {
            return ReturnNeverWithDummyTemp();
        }

        // 4. Build and install one handler frame per handled capability.
        var frameTemps = LowerHandleInstallFrames(handledCapabilities, armClosures, out int postsHeadPtrTemp);

        // 5. Lower the body under a row that has the handled capabilities discharged. The type expected
        // of the handle is that of its return arm, where it has one, and not of the body.
        var (bodyTemp, bodyType) = LowerHandleLowerBody(
            handle, handledCapabilities, capabilityInstances, returnArm is null ? request : request.WithoutExpectedType());

        // 6. Uninstall: restore each handled capability's global from this frame's own snapshot slot.
        LowerHandleUninstallFrames(handledCapabilities, frameTemps);

        // 7. The return arm transforms the body's final value; without one the value passes through.
        int currentResultTemp = LowerHandleApplyReturnArm(
            handle, returnArm, bodyTemp, bodyType, resultType, request);

        // 8. Fold the collected one-shot post-resume continuations over the result.
        int finalResultTemp = LowerHandleFoldPostsIfAny(handle, postsHeadPtrTemp, currentResultTemp, resultType, armsMakeReferenceCountedPosts, ownsPosts);
        return (finalResultTemp, resultType);
    }

    // Validates and groups the handler's arms: operation arms into opArms, the single return arm out.
    // Returns whether any arm was malformed (diagnostics already reported).
    private bool LowerHandleCollectArms(Expr.Handle handle, List<(CapabilitySymbol Capability, string OpName, HandlerArm Arm)> opArms, out HandlerArm? returnArm)
    {
        returnArm = null;
        bool malformed = false;
        foreach (var arm in handle.Arms)
        {
            if (arm.CapabilityName is null)
            {
                // The parser only produces a null capability for the `return` arm (anything else was a
                // parse error already).
                if (returnArm is not null)
                {
                    ReportDiagnostic(GetSpan(handle), "Duplicate 'return' arm in handler.", InvalidHandlerCode);
                    malformed = true;
                    continue;
                }

                if (arm.Parameters.Count != 1)
                {
                    ReportDiagnostic(GetSpan(handle), "The 'return' arm takes exactly one parameter.", InvalidHandlerCode);
                    malformed = true;
                    continue;
                }

                returnArm = arm;
                continue;
            }

            if (!_capabilitySymbols.TryGetValue(arm.CapabilityName, out var armCapability)
                || !armCapability.Operations.ContainsKey(arm.OperationName))
            {
                ReportDiagnostic(GetSpan(handle), $"Handler arm '{arm.CapabilityName}.{arm.OperationName}' does not name a declared capability operation.", InvalidHandlerCode);
                malformed = true;
                continue;
            }

            if (opArms.Any(x => ReferenceEquals(x.Capability, armCapability) && string.Equals(x.OpName, arm.OperationName, StringComparison.Ordinal)))
            {
                ReportDiagnostic(GetSpan(handle), $"Duplicate handler arm for '{arm.CapabilityName}.{arm.OperationName}'.", InvalidHandlerCode);
                malformed = true;
                continue;
            }

            opArms.Add((armCapability, arm.OperationName, arm));
        }

        return malformed;
    }

    // Every operation of each handled capability needs an arm; reports the missing ones.
    // Returns whether any operation was missing.
    private bool LowerHandleCheckArmCompleteness(Expr.Handle handle, List<CapabilitySymbol> handledCapabilities, List<(CapabilitySymbol Capability, string OpName, HandlerArm Arm)> opArms)
    {
        bool malformed = false;
        foreach (var capability in handledCapabilities)
        {
            foreach (var operation in capability.DeclaringSyntax.Operations)
            {
                if (!opArms.Any(x => ReferenceEquals(x.Capability, capability) && string.Equals(x.OpName, operation.Name, StringComparison.Ordinal)))
                {
                    ReportDiagnostic(GetSpan(handle), $"Handler for capability '{capability.Name}' must handle operation '{operation.Name}'.", InvalidHandlerCode);
                    malformed = true;
                }
            }
        }

        return malformed;
    }

    // Lowers each operation arm to a closure. Returns null when an arm's resume rewrite failed
    // (the diagnostic has been reported and the caller bails out).
    private List<(CapabilitySymbol Capability, int OpIndex, int ClosureTemp)>? LowerHandleLowerArmClosures(
        Expr.Handle handle,
        List<(CapabilitySymbol Capability, string OpName, HandlerArm Arm)> opArms,
        Dictionary<string, List<TypeRef>> capabilityInstances,
        TypeRef resultType)
    {
        var armClosures = new List<(CapabilitySymbol Capability, int OpIndex, int ClosureTemp)>();
        foreach (var (capability, opName, arm) in opArms)
        {
            var armLambda = BuildOperationArmLambda(capability, opName, arm, resultType);
            if (armLambda is null)
            {
                return null;
            }

            TypeRef expectedArmType = DetachRows(HandlerOperationType(
                capability,
                opName,
                capabilityInstances[capability.Name]));
            // The arm's own escaping result may reach the RC heap even though
            // MayExecuteUnderLiveHandlerPost applies here: unlike an ordinary call, EmitPerform's own
            // dispatch of this exact closure now always requests and releases the arena form of
            // whatever it returns (PlanPerformResultOwnership), so nothing downstream needs to be
            // conservative about it the way AllowsOrdinaryRcPlacement otherwise requires.
            bool savedLoweringHandlerArmOwnResult = _loweringHandlerArmOwnResult;
            _loweringHandlerArmOwnResult = true;
            var (closureTemp, closureType) = LowerExpr(
                armLambda,
                LoweredValueRequest.None.WithExpectedType(expectedArmType));
            _loweringHandlerArmOwnResult = savedLoweringHandlerArmOwnResult;
            UnifyArmWithOperation(capability, opName, capabilityInstances[capability.Name], closureType, arm.Parameters.Count);
            RecordResumeHovers(arm, expectedArmType, resultType);
            SubsumeCalleeRow(InnermostArrowRow(closureType, arm.Parameters.Count), GetSpan(handle));
            armClosures.Add((capability, OperationDeclIndex(capability, opName), closureTemp));
        }

        return armClosures;
    }

    // Builds and installs one handler frame per handled capability:
    // [0 .. globals-1]              snapshot of every handler-evidence global (taken before
    //                               any of this handle's frames install, so arms run under the
    //                               evidence in scope at installation, minus this handler)
    // [globals]                     pointer to the handle's shared posts-list head slot
    // [globals + 1 + opDeclIndex]   the arm closure per operation.
    private Dictionary<string, int> LowerHandleInstallFrames(
        List<CapabilitySymbol> handledCapabilities,
        List<(CapabilitySymbol Capability, int OpIndex, int ClosureTemp)> armClosures,
        out int postsHeadPtrTemp)
    {
        int globalCount = CapabilityGlobalCount;
        postsHeadPtrTemp = NewTemp();
        Emit(new IrInst.AllocStack(postsHeadPtrTemp, 8));
        int postsInitZeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(postsInitZeroTemp, 0));
        Emit(new IrInst.StoreMemOffset(postsHeadPtrTemp, 0, postsInitZeroTemp));

        var frameTemps = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var capability in handledCapabilities)
        {
            int frameTemp = NewTemp();
            Emit(new IrInst.AllocStack(frameTemp, (globalCount + 1 + capability.DeclaringSyntax.Operations.Count) * 8));
            for (int k = 0; k < globalCount; k++)
            {
                int snapshotTemp = NewTemp();
                Emit(new IrInst.LoadCapabilityHandler(snapshotTemp, k));
                Emit(new IrInst.StoreMemOffset(frameTemp, k * 8, snapshotTemp));
            }

            Emit(new IrInst.StoreMemOffset(frameTemp, globalCount * 8, postsHeadPtrTemp));
            foreach (var (armCapability, opIndex, closureTemp) in armClosures)
            {
                if (ReferenceEquals(armCapability, capability))
                {
                    Emit(new IrInst.StoreMemOffset(frameTemp, (globalCount + 1 + opIndex) * 8, closureTemp));
                }
            }

            frameTemps[capability.Name] = frameTemp;
        }

        foreach (var capability in handledCapabilities)
        {
            Emit(new IrInst.StoreCapabilityHandler(_capabilityIndices[capability.Name], frameTemps[capability.Name]));
        }

        return frameTemps;
    }

    // Lowers the body under a row that has the handled capabilities discharged: anything else it
    // performs flows through the fresh tail to the enclosing row.
    private (int BodyTemp, TypeRef BodyType) LowerHandleLowerBody(
        Expr.Handle handle,
        List<CapabilitySymbol> handledCapabilities,
        Dictionary<string, List<TypeRef>> capabilityInstances,
        LoweredValueRequest request)
    {
        var outerTail = NewTypeVar();
        var bodyRow = new TypeRef.TRow(
            handledCapabilities.Select(e => new TypeRef.TCapability(e, capabilityInstances[e.Name])).ToList(),
            outerTail);
        var savedAmbientRow = _ambientRow;
        _ambientRow = bodyRow;
        // Operations of the handled capabilities resolve dynamically (this handler's evidence) while
        // lowering the body — and a static provider for one of them is then an ambiguity error.
        var newlyHandled = handledCapabilities.Where(e => _lexicallyHandledCapabilities.Add(e.Name)).ToList();
        var (bodyTemp, bodyType) = LowerExpr(handle.Body, request);
        foreach (var handledCapability in newlyHandled)
        {
            _lexicallyHandledCapabilities.Remove(handledCapability.Name);
        }

        _ambientRow = savedAmbientRow;
        UnifyRows(outerTail, AmbientRow);
        return (bodyTemp, bodyType);
    }

    // Restores each handled capability's global from this frame's own snapshot slot.
    private void LowerHandleUninstallFrames(List<CapabilitySymbol> handledCapabilities, Dictionary<string, int> frameTemps)
    {
        foreach (var capability in handledCapabilities)
        {
            int capabilityIndex = _capabilityIndices[capability.Name];
            int previousTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(previousTemp, frameTemps[capability.Name], capabilityIndex * 8));
            Emit(new IrInst.StoreCapabilityHandler(capabilityIndex, previousTemp));
        }
    }

    // The return arm transforms the body's final value; without one the value passes through. A
    // body value the handle owns as a reference-counted result (an adopted perform result) is
    // handed to the return arm as a continuation applied under the owned-argument contract, so
    // the arm neither copies it at a scope boundary nor loses its release; any other value is
    // matched in place.
    private int LowerHandleApplyReturnArm(
        Expr.Handle handle,
        HandlerArm? returnArm,
        int bodyTemp,
        TypeRef bodyType,
        TypeRef resultType,
        LoweredValueRequest request)
    {
        if (returnArm is null)
        {
            Unify(resultType, bodyType);
            return bodyTemp;
        }

        if (OwnsRuntimeManagedHandleValue(bodyTemp))
        {
            return LowerHandleApplyReturnArmContinuation(handle, returnArm, bodyTemp, bodyType, resultType);
        }

        int bodySlot = NewLocal();
        Emit(new IrInst.StoreLocal(bodySlot, bodyTemp));
        var resultName = $"__handle_result_{_nextCapabilitySiteId++}";
        // The arm belongs to the function around the handle: it reads that function's names beside the
        // body's value.
        _scopes.Push(_scopes.Peek().SetItem(resultName, new Binding.Local(bodySlot, bodyType)));
        var scrutinee = new Expr.Var(resultName);
        AstSpans.Set(scrutinee, GetSpan(returnArm.Body));
        var returnMatch = new Expr.Match(scrutinee, [new MatchCase(returnArm.Parameters[0], returnArm.Body)], GetSpan(handle).Start);
        AstSpans.Set(returnMatch, GetSpan(returnArm.Body));
        var (returnTemp, returnType) = LowerExpr(returnMatch, request);
        _scopes.Pop();
        Unify(resultType, returnType);
        return returnTemp;
    }

    // Only this handle's own operation arms push onto its posts list, so a handle whose arms all
    // resume in tail position has nothing to fold and its result keeps the ownership the body or
    // the return arm gave it.
    private int LowerHandleFoldPostsIfAny(
        Expr.Handle handle,
        int postsHeadPtrTemp,
        int currentResultTemp,
        TypeRef resultType,
        bool releasesReferenceCountedPosts,
        bool ownsPosts)
    {
        if (PostFreeHandleSkipsFoldEnabled && !HandleCanLeavePost(handle))
        {
            return currentResultTemp;
        }

        if (!ownsPosts)
        {
            return LowerHandleFoldPosts(postsHeadPtrTemp, currentResultTemp, resultType, FoldPostRelease.Legacy(releasesReferenceCountedPosts));
        }

        return LowerHandleFoldOwnedPosts(postsHeadPtrTemp, currentResultTemp, resultType);
    }

    // Folds the collected one-shot post-resume continuations over the result, LIFO (the
    // most recent perform's continuation is innermost in the reduction), decrementing the
    // live-posts counter as each arena post is consumed. Posts run here — outside the handle — under
    // the enclosing evidence, matching the deep-handler reduction C[handle E[v] with h]. A result the
    // handle owns as a reference-counted value is handed to each post under the owned-argument
    // contract, so the fold's slot holds an owned reference-counted value before and after every
    // post and the final value is reference-counted.
    private int LowerHandleFoldPosts(int postsHeadPtrTemp, int currentResultTemp, TypeRef resultType, FoldPostRelease release)
    {
        int foldId = _nextCapabilitySiteId++;
        string foldLoopLabel = $"posts_fold_{foldId}";
        string foldDoneLabel = $"posts_fold_done_{foldId}";
        bool ownedResult = OwnsRuntimeManagedHandleValue(currentResultTemp)
            && HasCompleteCopyOut(resultType);
        int foldResultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(foldResultSlot, currentResultTemp));
        int foldHeadSlot = NewLocal();
        int initialHeadTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(initialHeadTemp, postsHeadPtrTemp, 0));
        Emit(new IrInst.StoreLocal(foldHeadSlot, initialHeadTemp));
        Emit(new IrInst.Label(foldLoopLabel));
        int headTemp = NewTemp();
        Emit(new IrInst.LoadLocal(headTemp, foldHeadSlot));
        int foldZeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(foldZeroTemp, 0));
        int hasCellTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasCellTemp, headTemp, foldZeroTemp));
        Emit(new IrInst.JumpIfFalse(hasCellTemp, foldDoneLabel));
        int postClosureTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(postClosureTemp, headTemp, 0));
        int foldInTemp = NewTemp();
        Emit(new IrInst.LoadLocal(foldInTemp, foldResultSlot));
        int foldOutTemp;
        if (ownedResult)
        {
            foldOutTemp = EmitOwnedContinuationCall(
                postClosureTemp, foldInTemp, resultType, resultType, $"posts_fold_{foldId}_post");
        }
        else
        {
            foldOutTemp = NewTemp();
            Emit(new IrInst.CallClosure(foldOutTemp, postClosureTemp, foldInTemp, PostArenaResultRequestWord()));
        }

        Emit(new IrInst.StoreLocal(foldResultSlot, foldOutTemp));
        int nextCellTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(nextCellTemp, headTemp, 8));
        Emit(new IrInst.StoreLocal(foldHeadSlot, nextCellTemp));
        EmitReleaseFoldedPost(postClosureTemp, headTemp, foldId, release);
        Emit(new IrInst.Jump(foldLoopLabel));
        Emit(new IrInst.Label(foldDoneLabel));
        int finalResultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(finalResultTemp, foldResultSlot));
        if (ownedResult)
        {
            MarkRuntimeManagedTemp(finalResultTemp, LoweredTempOwnershipReason.UnknownCallResult, type: resultType);
        }

        return finalResultTemp;
    }

    // A post that owns a captured reference-counted value (see PostLambdaRequest) is the fold's
    // only reference, released once the post has run; an arena post is reclaimed with its arena.
    private void EmitReleaseReferenceCountedPost(int postClosureTemp, int foldId, bool armsMakeReferenceCountedPosts)
    {
        if (!armsMakeReferenceCountedPosts || !EscapingClosureOwnsCapturesEnabled)
        {
            return;
        }

        string skipLabel = $"posts_fold_{foldId}_arena_post";
        int isCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(isCountedTemp, postClosureTemp));
        Emit(new IrInst.JumpIfFalse(isCountedTemp, skipLabel));
        Emit(new IrInst.RcDrop(postClosureTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(skipLabel));
    }

    private static bool PostFreeHandleSkipsFoldEnabled =>
        RuleSwitches.POSTFREEHANDLEFOLD;

    // The ownership word of a post call whose fold slot holds an arena value: bit 1 asks the post
    // for its result in the arena, so a post that produces a reference-counted value copies it out
    // and releases the original instead of handing the fold a reference it never releases.
    private int PostArenaResultRequestWord()
        => RuleSwitches.POSTARENARESULT
            ? EmitArenaResultRequestWord(-1)
            : -1;

    // A value the current function owns as a newly produced reference-counted result, as opposed
    // to a borrowed read of a binding whose own owner releases it.
    private bool OwnsRuntimeManagedHandleValue(int valueTemp)
        => IsRuntimeManagedResultTemp(valueTemp) && !IsBorrowedOwnershipTemp(valueTemp);

    // Whether a call result of this type is normalized by a copy-out that reproduces the whole
    // graph (strings, bytes, shallow-copyable ADTs, lists over such heads), so a reference-counted
    // copy shares nothing with the arguments the call borrowed.
    private bool HasCompleteCopyOut(TypeRef type)
        => GetCallCopyOutKind(type, out _, out _) is CopyOutKind.Shallow or CopyOutKind.List;

    // Applies the return arm as a continuation `given pattern -> body` to the body value the
    // handle owns. The arm belongs lexically to the enclosing context, so its capability row flows
    // to the enclosing row exactly as an operation arm's does.
    private int LowerHandleApplyReturnArmContinuation(
        Expr.Handle handle,
        HandlerArm returnArm,
        int bodyTemp,
        TypeRef bodyType,
        TypeRef resultType)
    {
        var continuation = (Expr.Lambda)BuildArmLambda(returnArm.Parameters, returnArm.Body, GetSpan(returnArm.Body));
        TypeRef continuationType = new TypeRef.TFun(bodyType, resultType) { Row = NewTypeVar() };
        (int closureTemp, TypeRef closureType) = LowerLambda(
            continuation,
            stackAllocateClosure: true,
            LoweredValueRequest.None.WithExpectedType(DetachRows(continuationType)));
        using (PushDiagnosticContext("in handler return arm"))
        {
            Unify(DetachRows(closureType), DetachRows(continuationType));
        }

        SubsumeCalleeRow(InnermostArrowRow(closureType, 1), GetSpan(handle));
        return EmitOwnedContinuationCall(
            closureTemp, bodyTemp, bodyType, Prune(resultType), $"handle_return_{_nextCapabilitySiteId++}");
    }

    /// <summary>
    /// Applies a continuation closure to a value the current function owns as a reference-counted
    /// result, under the ordinary closure call's ownership contract. The argument is retained when
    /// the closure's entry adopts reference-counted arguments (bit 62 of its packed word) and
    /// handed over with bit 0 of the ownership word set to that same flag. A result whose type has
    /// a complete copy-out layout is adopted when the closure reports a reference-counted result
    /// (bit 63) and normalized into a reference-counted copy otherwise, after which the original
    /// argument is released; a copy-type result cannot reach the argument, which is released after
    /// the call; any other result may still borrow the argument, which is then released only when
    /// the closure adopted its own retained reference or, asked for an arena result, reports the
    /// result contract. The returned temp is reference-counted
    /// exactly when the result type has a complete copy-out layout.
    /// </summary>
    private int EmitOwnedContinuationCall(
        int closureTemp,
        int argumentTemp,
        TypeRef argumentType,
        TypeRef resultType,
        string labelPrefix)
    {
        int acceptsFlagTemp = EmitClosureAcceptsRuntimeManagedArgumentFlag(closureTemp);
        int passedArgumentTemp = EmitConditionallyRetainedRuntimeArgument(argumentTemp, argumentType, acceptsFlagTemp);
        CopyOutKind copyOutKind = GetCallCopyOutKind(
            resultType,
            out int copySize,
            out IrInst.ListHeadCopyKind listHeadCopy);
        bool adoptsResult = copyOutKind is CopyOutKind.Shallow or CopyOutKind.List;
        bool asksArenaResult = !adoptsResult && !CanArenaReset(resultType) && ContinuationArenaResultEnabled;
        int returnsFlagTemp = adoptsResult || asksArenaResult ? EmitClosureReturnsRuntimeManagedFlag(closureTemp) : -1;
        int ownershipWordTemp = asksArenaResult ? EmitArenaResultRequestWord(acceptsFlagTemp) : acceptsFlagTemp;
        int callTarget = NewTemp();
        Emit(new IrInst.CallClosure(callTarget, closureTemp, passedArgumentTemp, ownershipWordTemp));
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, callTarget));
        if (adoptsResult)
        {
            string copyLabel = $"{labelPrefix}_copy_arena_result";
            string ownedLabel = $"{labelPrefix}_owned_result";
            Emit(new IrInst.JumpIfFalse(returnsFlagTemp, copyLabel));
            Emit(new IrInst.Jump(ownedLabel));
            Emit(new IrInst.Label(copyLabel));
            int copiedTemp = EmitRuntimeManagedResultCopyOut(callTarget, copyOutKind, listHeadCopy, copySize);
            Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
            Emit(new IrInst.Label(ownedLabel));
            EmitRuntimeManagedResultDrop(argumentTemp, argumentType);
        }
        else if (CanArenaReset(resultType))
        {
            EmitRuntimeManagedResultDrop(argumentTemp, argumentType);
        }
        else
        {
            EmitContinuationArgumentRelease(argumentTemp, argumentType, acceptsFlagTemp, returnsFlagTemp, labelPrefix);
        }

        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        if (adoptsResult)
        {
            MarkRuntimeManagedTemp(resultTemp, LoweredTempOwnershipReason.UnknownCallResult, type: resultType);
        }

        return resultTemp;
    }

    // Releases the argument of a continuation whose result has no complete copy-out once that result
    // cannot reach it: when the closure adopted its own retained reference, or when the result was
    // asked for in the arena (returnsFlagTemp >= 0) from a closure under the result contract (bit 63),
    // whose epilogue then copied a reference-counted result out and released the original. A
    // closure outside the contract may return a value that still borrows the argument, which is
    // then kept.
    private void EmitContinuationArgumentRelease(
        int argumentTemp,
        TypeRef argumentType,
        int acceptsFlagTemp,
        int returnsFlagTemp,
        string labelPrefix)
    {
        int releaseFlagTemp = acceptsFlagTemp;
        if (returnsFlagTemp >= 0)
        {
            releaseFlagTemp = NewTemp();
            Emit(new IrInst.OrInt(releaseFlagTemp, acceptsFlagTemp, returnsFlagTemp));
        }

        string keptLabel = $"{labelPrefix}_argument_kept";
        Emit(new IrInst.JumpIfFalse(releaseFlagTemp, keptLabel));
        EmitRuntimeManagedResultDrop(argumentTemp, argumentType);
        Emit(new IrInst.Label(keptLabel));
    }

    // A continuation result the caller neither adopts nor resets with the arena (a tuple, record or
    // other aggregate without a complete copy-out) is asked for in the arena (bit 1 of the ownership
    // word), so a closure that produces a reference-counted result copies it out and releases the
    // original instead of handing the caller a reference nothing releases.
    private static bool ContinuationArenaResultEnabled =>
        RuleSwitches.CONTINUATIONARENARESULT;

    /// <summary>
    /// Builds the closure for an operation arm: parameters become lambda parameters (complex
    /// patterns via a synthesized match), and each `resume` is rewritten away. A tail
    /// `resume(e)` becomes `e` ("resume with v" is exactly "return v to the perform site"); a
    /// one-shot `resume` — the scrutinee of a match or the value of a let, with work after —
    /// splits into the resume argument plus a post-resume continuation handed to the perform
    /// site. Returns null (with a diagnostic) when the arm uses `resume` in an unsupported
    /// position or has a path that never resumes.
    /// </summary>
    private Expr? BuildOperationArmLambda(CapabilitySymbol capability, string opName, HandlerArm arm, TypeRef handleResultType)
    {
        if (!TryRewriteResume(arm.Body, handleResultType, out var body, out var error))
        {
            ReportDiagnostic(GetSpan(arm.Body), $"In handler arm '{capability.Name}.{opName}': {error}", InvalidHandlerCode);
            return null;
        }

        return BuildArmLambda(arm.Parameters, body, GetSpan(arm.Body));
    }

    /// <summary>
    /// Builds the curried lambda binding an arm's parameters over its body. Plain variable patterns
    /// bind directly; anything else binds a fresh name and matches on it inside the lambda.
    /// </summary>
    private Expr BuildArmLambda(IReadOnlyList<Pattern> parameters, Expr body, TextSpan bodySpan)
    {
        var paramNames = new string[parameters.Count];
        for (int i = 0; i < parameters.Count; i++)
        {
            paramNames[i] = parameters[i] switch
            {
                Pattern.Var v => v.Name,
                _ => $"__arm_arg_{_nextCapabilitySiteId++}",
            };
        }

        for (int i = parameters.Count - 1; i >= 0; i--)
        {
            if (parameters[i] is Pattern.Var or Pattern.Wildcard)
            {
                continue;
            }

            var scrutinee = new Expr.Var(paramNames[i]);
            AstSpans.Set(scrutinee, GetSpan(parameters[i]));
            var match = new Expr.Match(scrutinee, [new MatchCase(parameters[i], body)], GetSpan(parameters[i]).Start);
            AstSpans.Set(match, bodySpan);
            body = match;
        }

        for (int i = parameters.Count - 1; i >= 0; i--)
        {
            var lambda = new Expr.Lambda(paramNames[i], body);
            AstSpans.Set(lambda, bodySpan);
            body = lambda;
        }

        return body;
    }

    private const string UnsupportedResumePosition =
        "'resume' is only supported in tail position, as the value of a let, or as the scrutinee of a match; bind its result with 'let' to move the work after it.";

    /// <summary>
    /// Rewrites the arm's <c>resume</c> calls away. On each execution path, <c>resume</c> must be
    /// called exactly once, in one of the supported positions:
    /// tail — <c>resume(e)</c> becomes <c>e</c>;
    /// let value — <c>let x = resume(v) in B</c> splits into <c>v</c> plus post <c>given x -&gt; B</c>;
    /// match scrutinee — <c>match resume(v) with cases</c> splits into <c>v</c> plus
    /// <c>given r -&gt; match r with cases</c>.
    /// A path that never resumes is an aborting arm (needs unwinding) and is rejected.
    /// </summary>
    private bool TryRewriteResume(Expr expr, TypeRef handleResultType, out Expr rewritten, out string error)
    {
        rewritten = expr;
        error = "";
        switch (ClassifyResumeArmShape(expr))
        {
            case ResumeArmShape.TailResume:
                Expr.Call call = (Expr.Call)expr;
                if (ExprReferencesName(call.Arg, "resume", shadowed: false))
                {
                    error = UnsupportedResumePosition;
                    return false;
                }

                rewritten = call.Arg;
                return true;

            case ResumeArmShape.OneShotLet:
                Expr.Let oneShotLet = (Expr.Let)expr;
                return TryRewriteResumeOneShotLet(oneShotLet, (Expr.Call)oneShotLet.Value, handleResultType, out rewritten, out error);

            case ResumeArmShape.Let:
                return TryRewriteResumeLet((Expr.Let)expr, handleResultType, out rewritten, out error);

            case ResumeArmShape.LetRecursive:
                return TryRewriteResumeLetRecursive((Expr.LetRecursive)expr, handleResultType, out rewritten, out error);

            case ResumeArmShape.If:
                return TryRewriteResumeIf((Expr.If)expr, handleResultType, out rewritten, out error);

            case ResumeArmShape.OneShotMatch:
                Expr.Match oneShotMatch = (Expr.Match)expr;
                return TryRewriteResumeOneShotMatch(oneShotMatch, (Expr.Call)oneShotMatch.Value, handleResultType, out rewritten, out error);

            case ResumeArmShape.MatchCases:
                return TryRewriteResumeMatchCases((Expr.Match)expr, handleResultType, out rewritten, out error);

            default:
                error = ExprReferencesName(expr, "resume", shadowed: false)
                    ? UnsupportedResumePosition
                    : "every path of an operation arm must call resume(...) (aborting arms need unwinding and are not supported).";
                return false;
        }
    }

    /// <summary>The arm-body node kinds <see cref="TryRewriteResume"/> distinguishes.</summary>
    private enum ResumeArmShape
    {
        TailResume,
        OneShotLet,
        Let,
        LetRecursive,
        If,
        OneShotMatch,
        MatchCases,
        Other,
    }

    private static ResumeArmShape ClassifyResumeArmShape(Expr expr) => expr switch
    {
        Expr.Call { Func: Expr.Var { Name: "resume" } } => ResumeArmShape.TailResume,
        Expr.Let { Value: Expr.Call { Func: Expr.Var { Name: "resume" } } } => ResumeArmShape.OneShotLet,
        Expr.Let => ResumeArmShape.Let,
        Expr.LetRecursive => ResumeArmShape.LetRecursive,
        Expr.If => ResumeArmShape.If,
        Expr.Match { Value: Expr.Call { Func: Expr.Var { Name: "resume" } } } => ResumeArmShape.OneShotMatch,
        Expr.Match => ResumeArmShape.MatchCases,
        _ => ResumeArmShape.Other,
    };

    /// <summary>
    /// True when <see cref="TryRewriteResume"/> splits a post-resume continuation off some path of
    /// this operation-arm body: it follows the same tail positions and stops at the same one-shot
    /// let and one-shot match nodes that become <see cref="BuildCapabilityPost"/> calls. An arm
    /// whose every path resumes in tail position runs as a plain call and never leaves a post.
    /// </summary>
    private static bool ResumeArmBodyCanLeavePost(Expr expr) => ClassifyResumeArmShape(expr) switch
    {
        ResumeArmShape.OneShotLet or ResumeArmShape.OneShotMatch => true,
        ResumeArmShape.Let => ResumeArmBodyCanLeavePost(((Expr.Let)expr).Body),
        ResumeArmShape.LetRecursive => ResumeArmBodyCanLeavePost(((Expr.LetRecursive)expr).Body),
        ResumeArmShape.If => ResumeArmBodyCanLeavePost(((Expr.If)expr).Then)
            || ResumeArmBodyCanLeavePost(((Expr.If)expr).Else),
        ResumeArmShape.MatchCases => ((Expr.Match)expr).Cases.Any(matchCase => ResumeArmBodyCanLeavePost(matchCase.Body)),
        _ => false,
    };

    /// <summary>True when some operation arm of <paramref name="handle"/> can leave a post pending.</summary>
    private static bool HandleCanLeavePost(Expr.Handle handle) =>
        handle.Arms.Any(arm => arm.CapabilityName is not null && ResumeArmBodyCanLeavePost(arm.Body));

    // One-shot let: `let x = resume(v) in B` splits into `v` plus post `given x -> B`.
    private bool TryRewriteResumeOneShotLet(Expr.Let oneShotLet, Expr.Call resumeCall, TypeRef handleResultType, out Expr rewritten, out string error)
    {
        rewritten = oneShotLet;
        error = "";
        if (ExprReferencesName(resumeCall.Arg, "resume", shadowed: false)
            || ExprReferencesName(oneShotLet.Body, "resume", shadowed: false))
        {
            error = "'resume' may run at most once per path (multi-shot handlers are out of scope).";
            return false;
        }

        rewritten = BuildCapabilityPost(oneShotLet.Name, oneShotLet.Body, resumeCall.Arg, handleResultType, oneShotLet);
        return true;
    }

    private bool TryRewriteResumeLet(Expr.Let let, TypeRef handleResultType, out Expr rewritten, out string error)
    {
        rewritten = let;
        error = "";
        if (ExprReferencesName(let.Value, "resume", shadowed: false))
        {
            error = UnsupportedResumePosition;
            return false;
        }

        if (!TryRewriteResume(let.Body, handleResultType, out var letBody, out error))
        {
            return false;
        }

        rewritten = CopySpan(let, let with { Body = letBody });
        return true;
    }

    private bool TryRewriteResumeLetRecursive(Expr.LetRecursive letRecursive, TypeRef handleResultType, out Expr rewritten, out string error)
    {
        rewritten = letRecursive;
        error = "";
        if (ExprReferencesName(letRecursive.Value, "resume", shadowed: false))
        {
            error = UnsupportedResumePosition;
            return false;
        }

        if (!TryRewriteResume(letRecursive.Body, handleResultType, out var letRecursiveBody, out error))
        {
            return false;
        }

        rewritten = CopySpan(letRecursive, letRecursive with { Body = letRecursiveBody });
        return true;
    }

    private bool TryRewriteResumeIf(Expr.If iff, TypeRef handleResultType, out Expr rewritten, out string error)
    {
        rewritten = iff;
        error = "";
        if (ExprReferencesName(iff.Cond, "resume", shadowed: false))
        {
            error = UnsupportedResumePosition;
            return false;
        }

        if (!TryRewriteResume(iff.Then, handleResultType, out var thenBody, out error)
            || !TryRewriteResume(iff.Else, handleResultType, out var elseBody, out error))
        {
            return false;
        }

        rewritten = CopySpan(iff, new Expr.If(iff.Cond, thenBody, elseBody));
        return true;
    }

    // One-shot match scrutinee: `match resume(v) with cases` splits into `v` plus
    // post `given r -> match r with cases`.
    private bool TryRewriteResumeOneShotMatch(Expr.Match oneShotMatch, Expr.Call scrutineeResume, TypeRef handleResultType, out Expr rewritten, out string error)
    {
        rewritten = oneShotMatch;
        error = "";
        if (ExprReferencesName(scrutineeResume.Arg, "resume", shadowed: false)
            || oneShotMatch.Cases.Any(c => ExprReferencesName(c.Body, "resume", shadowed: false)
                || (c.Guard is not null && ExprReferencesName(c.Guard, "resume", shadowed: false))))
        {
            error = "'resume' may run at most once per path (multi-shot handlers are out of scope).";
            return false;
        }

        var postParam = $"__resume_result_{_nextCapabilitySiteId++}";
        var postScrutinee = new Expr.Var(postParam);
        AstSpans.Set(postScrutinee, GetSpan(oneShotMatch));
        var postMatch = new Expr.Match(postScrutinee, oneShotMatch.Cases, oneShotMatch.Pos);
        AstSpans.Set(postMatch, AstSpans.GetOrDefault(oneShotMatch));
        rewritten = BuildCapabilityPost(postParam, postMatch, scrutineeResume.Arg, handleResultType, oneShotMatch);
        return true;
    }

    private bool TryRewriteResumeMatchCases(Expr.Match match, TypeRef handleResultType, out Expr rewritten, out string error)
    {
        rewritten = match;
        error = "";
        if (ExprReferencesName(match.Value, "resume", shadowed: false)
            || match.Cases.Any(c => c.Guard is not null && ExprReferencesName(c.Guard, "resume", shadowed: false)))
        {
            error = UnsupportedResumePosition;
            return false;
        }

        var cases = new List<MatchCase>(match.Cases.Count);
        foreach (var matchCase in match.Cases)
        {
            if (!TryRewriteResume(matchCase.Body, handleResultType, out var caseBody, out error))
            {
                return false;
            }

            cases.Add(new MatchCase(matchCase.Pattern, caseBody, matchCase.Guard));
        }

        rewritten = CopySpan(match, new Expr.Match(match.Value, cases, match.Pos));
        return true;
    }

    /// <summary>
    /// Builds the one-shot split node: the resume argument as the value returned to the perform
    /// site, and <c>given param -&gt; postBody</c> as the post-resume continuation.
    /// </summary>
    private Expr BuildCapabilityPost(string paramName, Expr postBody, Expr resumeArg, TypeRef handleResultType, Expr original)
    {
        var postLambda = new Expr.Lambda(paramName, postBody);
        AstSpans.Set(postLambda, AstSpans.GetOrDefault(original));
        var node = new CapabilityPostExpr(resumeArg, postLambda, handleResultType);
        AstSpans.Set(node, AstSpans.GetOrDefault(original));
        return node;
    }

    private static Expr CopySpan(Expr original, Expr copy)
    {
        AstSpans.Set(copy, AstSpans.GetOrDefault(original));
        return copy;
    }

    /// <summary>
    /// Unifies a lowered arm closure against the operation's type. A rewritten tail-resumptive arm
    /// returns exactly what it resumes with, so the arm closure's shape is the operation's own
    /// function type. The arm's capability rows are detached (replaced by fresh variables) first: the
    /// arm's real row belongs to the enclosing context, not to the operation's published type.
    /// </summary>
    private void UnifyArmWithOperation(CapabilitySymbol capability, string opName, IReadOnlyList<TypeRef> capabilityArgs, TypeRef armClosureType, int armParamCount)
    {
        var operation = capability.Operations[opName];
        if (operation.DeclaredSignature is not null && CountArrows(operation.DeclaredSignature) < armParamCount)
        {
            ReportDiagnostic(0, $"Handler arm '{capability.Name}.{opName}' has {armParamCount} parameter(s) but the operation takes {CountArrows(operation.DeclaredSignature)}.", InvalidHandlerCode);
            return;
        }

        TypeRef opType = HandlerOperationType(capability, opName, capabilityArgs);

        using (PushDiagnosticContext($"in handler arm '{capability.Name}.{opName}'"))
        {
            Unify(DetachRows(armClosureType), opType);
        }
    }

    // `resume` is rewritten away before the arm is lowered, so each mention records the
    // continuation's own type: the operation's result in, the handle expression's result out.
    private void RecordResumeHovers(HandlerArm arm, TypeRef armType, TypeRef handleResultType)
    {
        TypeRef operationResult = Prune(armType);
        for (int i = 0; i < arm.Parameters.Count && operationResult is TypeRef.TFun arrow; i++)
        {
            operationResult = Prune(arrow.Ret);
        }

        var resumeType = new TypeRef.TFun(operationResult, handleResultType);
        var pending = new Stack<Expr>();
        pending.Push(arm.Body);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.Var { Name: "resume" })
            {
                RecordHoverType(GetSpan(expression), "resume", resumeType);
                continue;
            }

            IEnumerable<Expr> children = expression is Expr.Call call ? [call.Func, call.Arg] : EnumerateChildren(expression);
            foreach (Expr child in children)
            {
                pending.Push(child);
            }
        }
    }

    private TypeRef HandlerOperationType(
        CapabilitySymbol capability,
        string operationName,
        IReadOnlyList<TypeRef> capabilityArguments)
    {
        CapabilityOperationSymbol operation = capability.Operations[operationName];
        return operation.DeclaredSignature is not null
            ? InstantiateCapabilitySignature(
                operation.DeclaredSignature,
                capability.TypeParameters,
                capabilityArguments)
            : operation.InferredType!;
    }

    private int CountArrows(TypeRef type)
    {
        int count = 0;
        var current = Prune(type);
        while (current is TypeRef.TFun funType)
        {
            count++;
            current = Prune(funType.Ret);
        }

        return count;
    }

    /// <summary>Copies a type with every arrow's row replaced by a fresh, unconstrained variable.</summary>
    private TypeRef DetachRows(TypeRef type)
    {
        type = Prune(type);
        return type switch
        {
            TypeRef.TFun funType => new TypeRef.TFun(DetachRows(funType.Arg), DetachRows(funType.Ret)) { Row = NewTypeVar() },
            TypeRef.TList list => new TypeRef.TList(DetachRows(list.Element)),
            TypeRef.TTuple tuple => new TypeRef.TTuple(tuple.Elements.Select(DetachRows).ToList()),
            TypeRef.TNamedType named => new TypeRef.TNamedType(named.Symbol, named.TypeArgs.Select(DetachRows).ToList()),
            _ => type,
        };
    }

    /// <summary>
    /// Eta-expands a first-class operation reference: <c>Clock.now</c> becomes
    /// <c>given a -&gt; Clock.now(a)</c> (curried to the signature's arity), so the perform happens
    /// at the eventual application site and normal closure lowering applies.
    /// </summary>
    private Expr BuildOperationEtaLambda(Expr.QualifiedVar qv, int arity)
    {
        var span = AstSpans.GetOrDefault(qv);
        var paramNames = Enumerable.Range(0, Math.Max(arity, 1))
            .Select(i => $"__op_arg_{_nextCapabilitySiteId++}_{i}")
            .ToList();

        Expr body = new Expr.QualifiedVar(qv.Module, qv.Name);
        AstSpans.Set(body, span);
        foreach (var paramName in paramNames)
        {
            var argVar = new Expr.Var(paramName);
            AstSpans.Set(argVar, span);
            body = new Expr.Call(body, argVar);
            AstSpans.Set(body, span);
        }

        for (int i = paramNames.Count - 1; i >= 0; i--)
        {
            body = new Expr.Lambda(paramNames[i], body);
            AstSpans.Set(body, span);
        }

        return body;
    }

    /// <summary>The row of the innermost arrow of a curried function type (where the capabilities fire).</summary>
    private TypeRef? InnermostArrowRow(TypeRef type, int paramCount)
    {
        var current = Prune(type);
        for (int i = 1; i < paramCount && current is TypeRef.TFun outer; i++)
        {
            current = Prune(outer.Ret);
        }

        return current is TypeRef.TFun inner ? inner.Row : null;
    }

    /// <summary>Resolves a written uses row to a <see cref="TypeRef.TRow"/>.</summary>
    private TypeRef ResolveNeedsRow(NeedsRowSyntax row)
    {
        var capabilities = new List<TypeRef.TCapability>();
        foreach (var capabilityRef in row.Capabilities)
        {
            if (!_capabilitySymbols.TryGetValue(capabilityRef.Name, out var symbol))
            {
                if (IsBuiltinRuntimeCapability(capabilityRef.Name))
                {
                    symbol = BuiltinRuntimeCapability(capabilityRef.Name);
                }
                else
                {
                    ReportDiagnostic(0, $"Unknown capability '{capabilityRef.Name}' in needs row.", UnknownCapabilityCode);
                    continue;
                }
            }

            if (capabilityRef.Args.Count != symbol.TypeParameters.Count)
            {
                ReportDiagnostic(0, $"Capability '{capabilityRef.Name}' expects {symbol.TypeParameters.Count} type argument(s) but got {capabilityRef.Args.Count}.", UnknownCapabilityCode);
                continue;
            }

            capabilities.Add(new TypeRef.TCapability(symbol, capabilityRef.Args.Select(ResolveTypeExpr).ToList()));
        }

        TypeRef? tail = null;
        if (row.TailVar is not null)
        {
            // Row variables written in one annotation share one inference variable by name
            // (`uses {A | e}` and `uses e` in the same signature are the same row).
            _annotationRowVars ??= new Dictionary<string, TypeRef>(StringComparer.Ordinal);
            if (!_annotationRowVars.TryGetValue(row.TailVar, out tail))
            {
                tail = NewTypeVar();
                _annotationRowVars[row.TailVar] = tail;
            }
        }

        return new TypeRef.TRow(capabilities, tail);
    }

    // Named row variables of the annotation currently being resolved (shared by name within one
    // annotation, fresh across annotations), plus the type-parameter scope for capability operation
    // signatures (`capability State(a) = | get : Unit -> a`).
    private Dictionary<string, TypeRef>? _annotationRowVars;
    private Dictionary<string, TypeRef>? _typeExprParamScope;

    // The type variables written in the inline parameter annotations of the function being lowered,
    // by name. An inline annotation reads like a whole-binding one, so a lowercase name is a type
    // variable, and one name is one variable across the parameters of the same function: a curry
    // stage shares its enclosing stage's names, while any other lambda starts with none.
    private Dictionary<string, TypeRef> _inlineAnnotationTypeVariables = new(StringComparer.Ordinal);

    private void EnterInlineAnnotationTypeVariables(Expr.Lambda lambda)
    {
        if (_curryStage is not { } stage || !ReferenceEquals(stage.Body, lambda))
        {
            _inlineAnnotationTypeVariables = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        }
    }

    private TypeRef ResolveInlineParameterAnnotation(TypeExpr annotation)
    {
        foreach (string name in CollectTypeParameterNames([annotation]).Order(StringComparer.Ordinal))
        {
            if (!_inlineAnnotationTypeVariables.ContainsKey(name) && !_typeSymbols.ContainsKey(name))
            {
                _inlineAnnotationTypeVariables[name] = NewTypeVar();
            }
        }

        Dictionary<string, TypeRef>? savedRowVars = _annotationRowVars;
        Dictionary<string, TypeRef>? savedParamScope = _typeExprParamScope;
        _annotationRowVars = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        _typeExprParamScope = savedParamScope is null
            ? new Dictionary<string, TypeRef>(_inlineAnnotationTypeVariables, StringComparer.Ordinal)
            : new Dictionary<string, TypeRef>(savedParamScope, StringComparer.Ordinal);
        foreach ((string name, TypeRef variable) in _inlineAnnotationTypeVariables)
        {
            _typeExprParamScope.TryAdd(name, variable);
        }

        try
        {
            return ResolveTypeExpr(annotation);
        }
        finally
        {
            _annotationRowVars = savedRowVars;
            _typeExprParamScope = savedParamScope;
        }
    }

    /// <summary>
    /// Resolves a user-written annotation with a fresh row-variable scope (and, for capability
    /// operation signatures, the capability's type parameters in scope).
    /// </summary>
    private TypeRef ResolveAnnotationType(TypeExpr typeExpr, IReadOnlyList<TypeParameterSymbol>? typeParamScope = null)
    {
        var savedRowVars = _annotationRowVars;
        var savedParamScope = _typeExprParamScope;
        _annotationRowVars = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        _typeExprParamScope = typeParamScope?.ToDictionary(
            tp => tp.Name,
            tp => (TypeRef)new TypeRef.TTypeParam(tp),
            StringComparer.Ordinal);
        try
        {
            return ResolveTypeExpr(typeExpr);
        }
        finally
        {
            _annotationRowVars = savedRowVars;
            _typeExprParamScope = savedParamScope;
        }
    }
}
