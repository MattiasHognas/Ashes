using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena closure never borrows a reference-counted closure it captures: the capture stores an arena
// copy of the captured closure, so the counted owner is released at the end of its scope as if nothing
// had captured it (GRC_NO_ARENACLOSURETWIN). A closure's body fixes how it reads its captures: the
// body of a counted closure reads them as counted owners and may retain them, hand them to a callee
// that takes them over, or reuse them in place. The arena copy therefore runs a twin of the label: a
// second lowering of the same lambda, in the scope it was defined in and with the same environment
// layout, in which no capture has an owner, so every capture is read as a view, as any arena value is.
// The copy is made by a dispatcher per captured function type: a closure in the arena is stored as it
// is; a counted one is matched by its code against every label of that type with a twin, whose
// environment copier copies each capture into the arena (a captured counted closure through the
// dispatcher of its own type) and builds the twin's closure over the copy. A closure of a label
// without a twin, or a capture no copy covers (a type variable, a big integer, a resource, the
// closure's own recursive self, an adoption record), answers no copy: the capture then stores the
// counted closure with a reference of its own that nothing releases. Twins are lowered only for the
// labels a dispatcher can meet, once the whole program is lowered.
public sealed partial class Lowering
{
    private static bool ArenaClosureTwinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACLOSURETWIN") is null;

    // What a twin of a closure label is lowered from: the lambda, the scopes it was defined in, the
    // code labels its captures were known by, and the code labels of the defining frame's slots.
    private sealed record ArenaClosureTwinSource(
        Expr.Lambda Lambda,
        ImmutableSortedDictionary<string, Binding>[] Scopes,
        IReadOnlyDictionary<string, string> KnownCaptureLabels,
        IReadOnlyDictionary<int, string> DefinitionKnownLabels,
        string? SelfName);

    // A self-recursive function of one parameter whose body has no loop (no tail or cons self-call,
    // so no loop context was opened for it), with no other name for itself and outside a coroutine
    // helper, has a twin too: the twin binds the function's name to itself, so its own calls run the
    // twin over the same arena environment. Before, a counted closure of such a function (a
    // top-level helper copied onto the counted heap by the normalizer of a closure capturing it)
    // had no arena copy, so neither had any closure capturing it, and an arena closure capturing one
    // kept a reference of its own to it that nothing released (GRC_NO_SELFRECURSIVEARENATWIN).
    private string? TwinSelfName(Expr.Lambda lambda, string? selfName, IReadOnlyList<string>? selfAliases)
        => selfName is not null
            && Environment.GetEnvironmentVariable("GRC_NO_SELFRECURSIVEARENATWIN") is null
            && selfAliases is not { Count: > 0 }
            && _tcoCtx is null
            && _pendingHelperCoroutine is null
            && lambda.Body is not Expr.Lambda
                ? selfName
                : RecursiveBinderOfTwin(lambda, selfName, selfAliases)?.Name;

    // A recursive function of several parameters, or one whose calls of itself are a loop, is lowered
    // again as its `let recursive` is, with a loop of its own (`Ashes.Text.trim` drops the white space
    // with one). Without a twin, no closure over a function using it had an arena copy: a task answering a
    // value with such a closure left the whole value counted. Only the closure of the function itself
    // has a twin, not one it answers for its first arguments. A program without a task has none:
    // ordinary code keeps a closure it cannot copy with an owner (GRC_NO_RECURSIVELOOPARENATWIN).
    private Expr.LetRecursive? RecursiveBinderOfTwin(Expr.Lambda lambda, string? selfName, IReadOnlyList<string>? selfAliases)
        => _usesAsync
            && _recursiveBinders.TryGetValue(lambda, out Expr.LetRecursive? binder)
            && string.Equals(binder.Name, selfName, StringComparison.Ordinal)
            && selfAliases is not { Count: > 0 }
            && _pendingHelperCoroutine is null
            && Environment.GetEnvironmentVariable("GRC_NO_RECURSIVELOOPARENATWIN") is null
                ? binder
                : null;

    // The `let recursive` each function lowered as one is bound by.
    private readonly Dictionary<Expr.Lambda, Expr.LetRecursive> _recursiveBinders = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<string, ArenaClosureTwinSource> _arenaClosureTwinSources = new(StringComparer.Ordinal);

    // Twin labels by closure label; null when the label has no twin.
    private readonly Dictionary<string, string?> _arenaClosureTwinLabels = new(StringComparer.Ordinal);

    // Labels some closure of which is built on the counted heap.
    private readonly HashSet<string> _countedClosureLabels = new(StringComparer.Ordinal);

    // Dispatchers by the printed captured function type, with the type they answer for.
    private readonly Dictionary<string, (string Label, TypeRef Type)> _arenaClosureCopyDispatchers = new(StringComparer.Ordinal);

    // Environment copiers by closure label: null when the label's closure cannot be copied.
    private readonly Dictionary<string, string?> _arenaEnvironmentCopierLabels = new(StringComparer.Ordinal);

    // The known code labels of the captures of the lambda a twin lowers, by capture name.
    private IReadOnlyDictionary<string, string>? _forcedCopyKnownCaptureLabels;

    private void NoteCountedClosureLabel(string label, bool runtimeManaged)
    {
        if (runtimeManaged)
        {
            _countedClosureLabels.Add(label);
        }
    }

    private void RecordArenaClosureTwinSource(
        string label,
        Expr.Lambda lambda,
        string? selfName,
        bool selfOrGroup,
        IReadOnlyList<string> captures,
        IReadOnlyDictionary<int, string> knownCaptureLabels,
        LowerLambdaCoreFrame enclosing)
    {
        if (!ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _collectInferredTraitElaboration
            || selfOrGroup
            || captures.Count == 0)
        {
            return;
        }

        Dictionary<string, string> known = new(StringComparer.Ordinal);
        foreach ((int index, string knownLabel) in knownCaptureLabels)
        {
            if (index < captures.Count)
            {
                known[captures[index]] = knownLabel;
            }
        }

        _arenaClosureTwinSources[label] = new ArenaClosureTwinSource(lambda, enclosing.Scopes, known, enclosing.KnownFunctionLabelsBySlot, selfName);
        RecordEvidenceBodyTwinDictionaries(label, captures);
        RecordDictionaryEntryTwin(label, lambda);
    }

    // A counted closure owner an arena closure may store an arena copy of.
    private bool CanArenaCopyCapturedClosure(OwnershipInfo owned)
        => ArenaClosureTwinEnabled
            && GeneralRcEnabled
            && owned is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false, Type: { } type }
            && Prune(type) is TypeRef.TFun
            && !ContainsUnresolvedLayoutType(type, []);

    // The value an arena closure's environment stores for a captured counted closure: its arena copy
    // running the label's twin, or the closure itself with a reference of its own where none exists.
    private int EmitArenaClosureCaptureCopy(int closureTemp, TypeRef type)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, closureTemp));
        string doneLabel = NewLabel("arena_closure_copy_done");
        string keptLabel = NewLabel("arena_closure_copy_kept");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(type), zeroTemp, closureTemp));
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, keptLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keptLabel));
        int keptTemp = NewTemp();
        Emit(new IrInst.RcDup(keptTemp, closureTemp, RuntimeManaged: true));
        // The environment is seen to hold the reference its owned slot releases, so a result that
        // reaches the environment keeps the slot.
        Emit(new IrInst.StoreLocal(resultSlot, keptTemp));
        OwnKeptClosureCapture(keptTemp, type);
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // The reference a region closure takes to a counted closure that has no arena copy (`let g =
    // hold(1)` over a file, then `let pick v = g`) had no owner. In the program entry, outside a
    // loop, it gets an owned slot of the entry, released at the program's normal end, behind every
    // read of the closure over it (GRC_NO_ENTRYKEPTCLOSURECAPTURE). In a function it gets an owned
    // slot of the function, released as any call result's is: at the return where the result cannot
    // reach it, at the back edge of the round that took it where no successor can
    // (GRC_NO_FUNCTIONKEPTCLOSURECAPTURE).
    private void OwnKeptClosureCapture(int keptTemp, TypeRef type)
    {
        bool atProgramEntry = _lambdaDepth == 0
            && _activeFunctionOrigin is { Kind: IrFunctionOriginKind.ProgramEntry }
            && (_tcoCtx ?? _generalRcBackEdgeLoop) is null;
        if (Environment.GetEnvironmentVariable(atProgramEntry ? "GRC_NO_ENTRYKEPTCLOSURECAPTURE" : "GRC_NO_FUNCTIONKEPTCLOSURECAPTURE") is not null
            || _inCoroutineBody
            || ContainsUnresolvedLayoutType(type, []))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, keptTemp));
        TcoContext? context = _tcoCtx;
        _tcoCtx = LoopOfCurrentFrame();
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(type));
        _tcoCtx = context;
    }

    private string ArenaClosureCopyDispatcherLabel(TypeRef type)
    {
        TypeRef resolved = ResolveTypeDeep(type);
        string key = Pretty(resolved);
        if (_arenaClosureCopyDispatchers.TryGetValue(key, out (string Label, TypeRef Type) existing))
        {
            return existing.Label;
        }

        string label = $"__arena_closure_copy_{_arenaClosureCopyDispatchers.Count}";
        _arenaClosureCopyDispatchers[key] = (label, resolved);
        return label;
    }

    // Once the whole program is lowered: every requested dispatcher, with the twins and environment
    // copiers it calls and the dispatchers those request in turn.
    private void SynthesizeArenaClosureCopiers()
    {
        if (_collectInferredTraitElaboration || _diag.StructuredErrors.Count > 0)
        {
            return;
        }

        CollectLabelsWithoutArenaTwin();
        HashSet<string> synthesized = new(StringComparer.Ordinal);
        while (true)
        {
            List<(string Label, TypeRef Type)> pending = [.. _arenaClosureCopyDispatchers.Values
                .Where(entry => !synthesized.Contains(entry.Label))];
            if (pending.Count == 0)
            {
                return;
            }

            foreach ((string label, TypeRef type) in pending)
            {
                synthesized.Add(label);
                SynthesizeArenaClosureCopyDispatcher(label, type);
            }
        }
    }

    // The labels in the order the dispatchers name them, for as long as none is added: a program has
    // thousands of labels and dispatchers, and labels are only ever added.
    private (int Counted, int Normalized, List<string> Labels) _labelsMetCounted = (0, 0, []);

    private (int Count, List<string> Labels) _arenaClosureTwinSourceLabels = (0, []);

    private List<string> LabelsMetCounted()
    {
        if (_labelsMetCounted.Counted != _countedClosureLabels.Count || _labelsMetCounted.Normalized != _runtimeManagedClosureNormalizerLabels.Count)
        {
            _labelsMetCounted = (_countedClosureLabels.Count, _runtimeManagedClosureNormalizerLabels.Count,
                [.. _countedClosureLabels.Union(_runtimeManagedClosureNormalizerLabels.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
        }

        return _labelsMetCounted.Labels;
    }

    private List<string> ArenaClosureTwinSourceLabels()
    {
        if (_arenaClosureTwinSourceLabels.Count != _arenaClosureTwinSources.Count)
        {
            _arenaClosureTwinSourceLabels = (_arenaClosureTwinSources.Count, [.. _arenaClosureTwinSources.Keys.Order(StringComparer.Ordinal)]);
        }

        return _arenaClosureTwinSourceLabels.Labels;
    }

    private void SynthesizeArenaClosureCopyDispatcher(string label, TypeRef type)
    {
        List<(string ClosureLabel, string Copier)> candidates = [];
        // A label is met counted when one of its closures is built counted or copied onto the
        // counted heap through its environment normalizer.
        foreach (string closureLabel in LabelsMetCounted())
        {
            if (_closureLabelTypes.TryGetValue(closureLabel, out TypeRef? closureType)
                && (TypesStructurallyEqual(ResolveTypeDeep(closureType), type) || EvidenceBodyLabelAnswersType(closureLabel, closureType, type) || EvidenceCaptureTypeAnswersLabel(type, closureType) || DictionaryEntryLabelAnswersType(closureLabel, closureType, type) || OpenStageLabelAnswersType(closureLabel, closureType, type))
                && ArenaEnvironmentCopierLabel(closureLabel) is { } copier)
            {
                candidates.Add((closureLabel, copier));
            }
        }

        candidates = _independentClosureCopyDispatchers.Contains(label)
            ? IndependentClosureCopyCandidates(type)
            : [.. candidates, .. InstanceArenaEnvironmentCopierCandidates(label, type, [.. candidates.Select(candidate => candidate.ClosureLabel)])];
        SynthesizedBodyState saved = BeginSynthesizedBody();
        NewLocal();
        int argumentSlot = NewLocal();
        int resultSlot = NewLocal();
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, argumentSlot));
        Emit(new IrInst.StoreLocal(resultSlot, sourceTemp));
        string doneLabel = NewLabel("arena_closure_copy_dispatch_done");
        if (!_arenaAcceptingClosureCopyDispatchers.Contains(label))
        {
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, sourceTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int environmentTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(environmentTemp, sourceTemp, 8));
        EmitArenaClosureCopyOfEmptyEnvironment(sourceTemp, EmptyEnvironmentTestTemp(label, sourceTemp, environmentTemp), zeroTemp, resultSlot, doneLabel);
        Emit(new IrInst.StoreLocal(resultSlot, zeroTemp));
        int codeTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(codeTemp, sourceTemp, 0));
        foreach ((string closureLabel, string copier) in candidates)
        {
            EmitArenaClosureCopyDispatchCase(closureLabel, copier, codeTemp, environmentTemp, resultSlot, doneLabel);
            if (_arenaAcceptingClosureCopyDispatchers.Contains(label) || TwinMayBeCounted(closureLabel))
            {
                EmitArenaClosureCopyDispatchTwinCase(closureLabel, copier, codeTemp, environmentTemp, resultSlot, doneLabel);
            }
        }

        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        Emit(new IrInst.Return(resultTemp));
        AddArenaClosureCopyFunction(label, Pretty(type));
        RestoreEnclosingBodyState(saved);
    }

    // An arena copy handed to a function that returns a counted closure (`wrapped(0)(single(9))`, a loop
    // giving back its entry closure) is copied onto the counted heap through the twin's own
    // environment normalizer, and that counted closure runs the twin. A dispatcher knowing only the
    // label itself took it for a closure without a copy and left it behind. The twin's environment
    // has its label's layout, so the label's copier copies it (GRC_NO_COUNTEDTWINCLOSURECOPY).
    private bool TwinMayBeCounted(string closureLabel)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDTWINCLOSURECOPY") is null
            && ArenaClosureTwinLabel(closureLabel) is { } twin
            && _runtimeManagedClosureNormalizerLabels.ContainsKey(twin);

    // A counted closure without an environment captures nothing: a byte copy of the closure cell is
    // the whole copy, running the same code.
    private void EmitArenaClosureCopyOfEmptyEnvironment(int sourceTemp, int environmentTemp, int zeroTemp, int resultSlot, string doneLabel)
    {
        string capturesLabel = NewLabel("arena_closure_copy_has_environment");
        int emptyTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(emptyTemp, environmentTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(emptyTemp, capturesLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, sourceTemp, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(capturesLabel));
    }

    private void EmitArenaClosureCopyDispatchCase(
        string closureLabel,
        string copier,
        int codeTemp,
        int environmentTemp,
        int resultSlot,
        string doneLabel)
    {
        string nextLabel = NewLabel("arena_closure_copy_dispatch_next");
        int knownCodeTemp = NewTemp();
        Emit(new IrInst.LoadFuncAddr(knownCodeTemp, closureLabel));
        int matchesTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(matchesTemp, codeTemp, knownCodeTemp));
        Emit(new IrInst.JumpIfFalse(matchesTemp, nextLabel));
        int noEnvironmentTemp = NewTemp();
        // A dispatcher's own environment argument is zero, or the depth an independent copy may
        // still go, which its copiers pass on.
        Emit(new IrInst.LoadLocal(noEnvironmentTemp, 0));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, copier, noEnvironmentTemp, environmentTemp));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(nextLabel));
    }

    private void AddArenaClosureCopyFunction(string label, string layoutKey)
        => AddFunction(
            new IrFunction(label, new List<IrInst>(_inst), _nextLocalSlot, _nextTempSlot, true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.ClosureEnvironmentNormalizer,
                CompilerOwner: new CompilerFunctionOwner(CompilerFunctionOwnerKind.RuntimeLayout, layoutKey),
                StableDiscriminator: layoutKey));

    // The copier of the label's environment into the arena, answering the twin's closure over the
    // copy, or 0 when a captured counted closure had no copy.
    private string? ArenaEnvironmentCopierLabel(string closureLabel)
    {
        if (_arenaEnvironmentCopierLabels.TryGetValue(closureLabel, out string? existing))
        {
            return existing;
        }

        List<TypeRef>? plan = ArenaEnvironmentCopyPlan(closureLabel);
        string? twin = plan is null ? null : ArenaClosureTwinLabel(closureLabel);
        string? label = twin is null ? null : closureLabel + "$arena_twin_copy";
        _arenaEnvironmentCopierLabels.Add(closureLabel, label);
        if (label is not null)
        {
            SynthesizeEvidenceAwareEnvironmentCopier(closureLabel, label, twin!, plan!);
        }

        return label;
    }

    // The type of every capture, in environment order; null when one has no complete arena copy.
    private List<TypeRef>? ArenaEnvironmentCopyPlan(string closureLabel)
    {
        if (!_arenaClosureTwinSources.TryGetValue(closureLabel, out ArenaClosureTwinSource? source)
            || !_closureLayoutsByLabel.TryGetValue(closureLabel, out (IReadOnlyList<string> Captures, int Records) layout)
            || layout.Records != 0
            || layout.Captures.Count == 0)
        {
            return null;
        }

        List<TypeRef> plan = [];
        foreach (string capture in layout.Captures)
        {
            if (LookupInScopes(source.Scopes, capture) is not { } binding
                || binding is Binding.Self or Binding.Intrinsic or Binding.ExternalFunction or Binding.PreludeValue)
            {
                return null;
            }

            TypeRef type = binding switch
            {
                Binding.Scheme scheme => scheme.S.Body,
                Binding.EnvScheme scheme => scheme.S.Body,
                _ => binding.Type,
            };
            TypeRef resolved = Prune(ResolveTypeDeep(ConstrainedValueCaptureType(binding, type)));
            if (!ArenaEnvironmentCaptureCopyable(resolved) && !IsCapturedDictionary(capture, resolved))
            {
                return null;
            }

            plan.Add(resolved);
        }

        return plan;
    }

    private bool ArenaEnvironmentCaptureCopyable(TypeRef type)
        => type is TypeRef.TFun
            || CanArenaReset(type)
            || (!ContainsUnresolvedLayoutType(type, []) && ArenaCopySharesNothingValue(type));

    private static Binding? LookupInScopes(ImmutableSortedDictionary<string, Binding>[] scopes, string name)
    {
        foreach (ImmutableSortedDictionary<string, Binding> scope in scopes)
        {
            if (scope.TryGetValue(name, out Binding? binding))
            {
                return binding;
            }
        }

        return null;
    }

    private void SynthesizeArenaEnvironmentCopier(string label, string twin, List<TypeRef> plan)
    {
        SynthesizedBodyState saved = BeginSynthesizedBody();
        NewLocal();
        int argumentSlot = NewLocal();
        int resultSlot = NewLocal();
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, argumentSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(resultSlot, zeroTemp));
        int environmentTemp = NewTemp();
        Emit(new IrInst.Alloc(environmentTemp, plan.Count * 8));
        string doneLabel = NewLabel("arena_environment_copy_done");
        for (int index = 0; index < plan.Count; index++)
        {
            int fieldTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(fieldTemp, sourceTemp, index * 8));
            Emit(new IrInst.StoreMemOffset(environmentTemp, index * 8, EmitArenaEnvironmentCaptureCopy(fieldTemp, plan[index], zeroTemp, doneLabel)));
        }

        int closureTemp = NewTemp();
        Emit(new IrInst.MakeClosure(
            closureTemp,
            twin,
            environmentTemp,
            plan.Count * 8,
            ReturnsRuntimeManaged: _bodyRuntimeManagedByLabel.GetValueOrDefault(twin),
            AcceptsRuntimeManagedArgument: _runtimeNormalizedFunctionArgumentLabels.Contains(twin)));
        Emit(new IrInst.StoreLocal(resultSlot, closureTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        Emit(new IrInst.Return(resultTemp));
        AddArenaClosureCopyFunction(label, label);
        RestoreEnclosingBodyState(saved);
    }

    // One capture's arena copy: a copy type as it is, a closure through its type's dispatcher (an
    // arena closure as it is, a counted one of a type left with variables has none), anything else
    // by the copy that shares nothing with it.
    private int EmitArenaEnvironmentCaptureCopy(int fieldTemp, TypeRef type, int zeroTemp, string noCopyLabel)
    {
        if (CanArenaReset(type))
        {
            return fieldTemp;
        }

        if (type is TypeRef.TTuple dictionary && IsTupleOfFunctions(dictionary))
        {
            return EmitCapturedDictionaryCopy(fieldTemp, dictionary, zeroTemp, noCopyLabel);
        }

        if (type is not TypeRef.TFun)
        {
            EmitJumpUnlessCaptureSolelyOwned(fieldTemp, type, noCopyLabel);
            return EmitSharesNothingArenaCopy(fieldTemp, type);
        }

        if (_independentCopierActive)
        {
            return EmitIndependentCaptureCopy(fieldTemp, type, zeroTemp, noCopyLabel);
        }

        int copySlot = NewLocal();
        Emit(new IrInst.StoreLocal(copySlot, fieldTemp));
        string storedLabel = NewLabel("arena_environment_capture_stored");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, fieldTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, storedLabel));
        if (!_evidenceBodyCopierActive && (ContainsUnresolvedLayoutType(type, []) || HasFreeTypeVariables(type)))
        {
            Emit(new IrInst.Jump(noCopyLabel));
        }
        else
        {
            int copyTemp = NewTemp();
            Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(type), zeroTemp, fieldTemp));
            int copiedTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(copiedTemp, noCopyLabel));
            Emit(new IrInst.StoreLocal(copySlot, copyTemp));
        }

        Emit(new IrInst.Label(storedLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, copySlot));
        return storedTemp;
    }

    // Whether a value type is left with a variable; an arrow's capability row is not a value type.
    private bool HasFreeTypeVariables(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TVar or TypeRef.TTypeParam => true,
            TypeRef.TFun function => HasFreeTypeVariables(function.Arg) || HasFreeTypeVariables(function.Ret),
            TypeRef.TList list => HasFreeTypeVariables(list.Element),
            TypeRef.TPtr pointer => HasFreeTypeVariables(pointer.Pointee),
            TypeRef.TTuple tuple => tuple.Elements.Any(HasFreeTypeVariables),
            TypeRef.TNamedType named => named.TypeArgs.Any(HasFreeTypeVariables),
            _ => false,
        };

    private string? ArenaClosureTwinLabel(string closureLabel)
    {
        if (_arenaClosureTwinLabels.TryGetValue(closureLabel, out string? existing))
        {
            return existing;
        }

        if (_labelsWithoutArenaTwin.Contains(closureLabel))
        {
            return null;
        }

        bool savedInTwin = _inArenaClosureTwin;
        _inArenaClosureTwin = true;
        string? twin = LowerArenaClosureTwinOfLabel(closureLabel);
        _inArenaClosureTwin = savedInTwin;
        _arenaClosureTwinLabels.Add(closureLabel, twin);
        return twin;
    }

    // Lowers the label's lambda again, in the scopes it was defined in and with its environment
    // layout and known capture labels, with no owner in scope: every capture is read as a view.
    private string? LowerArenaClosureTwin(string closureLabel)
    {
        if (!_arenaClosureTwinSources.TryGetValue(closureLabel, out ArenaClosureTwinSource? source)
            || !_closureLayoutsByLabel.TryGetValue(closureLabel, out (IReadOnlyList<string> Captures, int Records) layout)
            || !_closureLabelTypes.TryGetValue(closureLabel, out TypeRef? labelType)
            || ResolveTypeDeep(labelType) is not TypeRef.TFun functionType
            || (HasFreeTypeVariables(functionType) && !IsEvidenceBodyTwinLabel(closureLabel) && !IsDictionaryEntryTwinLabel(closureLabel) && !_openStageTwinLabels.Contains(closureLabel)))
        {
            return null;
        }

        string twin = closureLabel + "$arena_twin";
        int diagnosticsBefore = _diag.StructuredErrors.Count;
        Dictionary<Expr.Lambda, string> appliedLabels = _appliedLambdaLabels;
        _appliedLambdaLabels = new(appliedLabels, ReferenceEqualityComparer.Instance);
        ElementSpecializationSavedContext saved = EnterElementSpecializationContext([]);
        SpecializationOwnershipSnapshot? ownership = SpecializationOwnershipScopeEnabled ? null : EnterTwinOwnershipScope();
        EnterTwinScopes(source);
        _forcedCopyCaptures = layout.Captures;
        _forcedCopyKnownCaptureLabels = source.KnownCaptureLabels;
        _definitionScopeKnownLabels = source.DefinitionKnownLabels;
        _forcedCaptureLabels.Add(twin);
        Dictionary<string, List<ActiveTraitDictionaryParameter>>? savedDictionaries = EnterEvidenceBodyTwinDictionaries(closureLabel);
        SeedEvidenceTwinParameterTypes(closureLabel, source.Lambda, functionType);
        try
        {
            LowerTwinLambda(source, functionType, twin);

            bool sameLayout = _closureLayoutsByLabel.TryGetValue(twin, out (IReadOnlyList<string> Captures, int Records) twinLayout)
                && twinLayout.Records == 0
                && twinLayout.Captures.SequenceEqual(layout.Captures, StringComparer.Ordinal);
            if (_diag.StructuredErrors.Count > diagnosticsBefore || !sameLayout)
            {
                _diag.TruncateTo(diagnosticsBefore);
                return null;
            }

            return twin;
        }
        finally
        {
            _forcedCopyCaptures = null;
            _forcedCopyKnownCaptureLabels = null;
            _definitionScopeKnownLabels = null;
            LeaveEvidenceBodyTwinDictionaries(savedDictionaries);
            LeaveSpecializationOwnershipScope(ownership);
            LeaveElementSpecializationContext(saved);
            _appliedLambdaLabels = appliedLabels;
        }
    }

    private void LowerTwinLambda(ArenaClosureTwinSource source, TypeRef.TFun functionType, string twin)
    {
        LoweredValueRequest request = LoweredValueRequest.None with { ExpectedType = functionType };
        if (RecursiveBinderOfTwin(source.Lambda, source.SelfName, null) is { } binder)
        {
            LowerLetRecursiveLambdaValue(binder, source.Lambda, functionType, request, forcedLabel: twin);
            return;
        }

        LowerLambdaCore(
            source.Lambda,
            selfName: source.SelfName,
            selfType: source.SelfName is null ? null : functionType,
            stackAllocateClosure: false,
            forcedLabel: twin,
            request: request);
    }

    private void EnterTwinScopes(ArenaClosureTwinSource source)
    {
        _scopes.Clear();
        for (int index = source.Scopes.Length - 1; index >= 0; index--)
        {
            _scopes.Push(source.Scopes[index]);
        }
    }

    // With the specialization ownership scope switched off, a twin still sees no owner.
    private SpecializationOwnershipSnapshot EnterTwinOwnershipScope()
    {
        var snapshot = new SpecializationOwnershipSnapshot(
            _ownershipScopes.ToArray(),
            _ownedValuesByName.ToDictionary(entry => entry.Key, entry => new List<OwnershipInfo>(entry.Value), StringComparer.Ordinal),
            new Dictionary<string, string>(_ownershipAliases, StringComparer.Ordinal));
        _ownershipScopes.Clear();
        _ownedValuesByName.Clear();
        _ownershipAliases.Clear();
        return snapshot;
    }
}
