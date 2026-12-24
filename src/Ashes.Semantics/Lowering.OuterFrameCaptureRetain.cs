using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A reference-counted closure built inside a nested function (a curried stage, a constrained
    // function's evidence-applied stage) that captures a let owner of an enclosing function reads
    // the owner through its own environment: the closure is built once per call of the nested
    // function, so it cannot take that owner over. Its environment retains the value (or holds a
    // complete counted copy of an arena one) and its dropper releases it, while the enclosing
    // function keeps releasing its owner (GRC_NO_OUTERFRAMECAPTURERETAIN).
    private bool RetainsOuterFrameCapture(OwnershipInfo? owned, LoweredValueRequest request)
        => RetainsOuterFrameCapture(owned, partType: null, request);

    private bool RetainsOuterFrameCapture(OwnershipInfo? owned, TypeRef? partType, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_OUTERFRAMECAPTURERETAIN") is null
            && request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && CanTestRepresentation
            && owned is
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                PerceusPatternOwner: false,
                Type: { } type,
            }
            && owned.FrameDepth < _lambdaDepth
            && (partType is not null
                ? RetainsOuterFramePart(partType)
                : Prune(type) is TypeRef.TFun function
                    ? RetainsOuterFrameClosure(function)
                    : !CanArenaReset(Prune(type)) && (DeepCopyIsComplete(type) || RetainsOuterFrameClosureHolder(type)));

    // A counted list (or another value) holding closures an enclosing function owns (`let fs = let a =
    // g(1) in let b = g(2) in [a, b]`, read by a curried function whose stage closure captures it) has
    // no arena copy, but a counted one, made as a closure's environment normalizer makes it. Taken
    // over instead, the owner no longer released it, and the stage's dropper released it once per call
    // of the function: never called, the list stayed behind, and called twice, it was freed while still
    // read (GRC_NO_OUTERFRAMECLOSUREHOLDERRETAIN).
    private bool RetainsOuterFrameClosureHolder(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_OUTERFRAMECLOSUREHOLDERRETAIN") is null
            && !ContainsUnresolvedLayoutType(Prune(type), [])
            && CanRuntimeNormalizeClosureCapture(type);

    // A counted closure an enclosing function owns (`let p = mk(5)`, read by a function whose stage
    // closure captures it) is retained the same way. Taken over instead, the stage's dropper released
    // the enclosing function's reference once per call, and the closure was freed while its owner
    // still held it (GRC_NO_OUTERFRAMECLOSURERETAIN).
    private bool RetainsOuterFrameClosure(TypeRef.TFun function)
        => Environment.GetEnvironmentVariable("GRC_NO_OUTERFRAMECLOSURERETAIN") is null
            && !ContainsUnresolvedLayoutType(function, []);

    // An owner a counted closure captures moves into its environment, unless the environment took a
    // reference of its own; a closure stored there may be an arena one, so its release asks first.
    private void TakeOverOrRetainOwnedCapture(OwnershipInfo owned, int environmentOffset, LoweredValueRequest request)
    {
        if (!RetainsOuterFrameCapture(owned, request))
        {
            owned.CapturedByClosure = true;
            owned.ReleaseKind = ResourceReleaseKind.Moved;
        }
        else if (IsFunctionOwnership(owned))
        {
            _guardedCaptureOffsets.Add(environmentOffset);
        }
    }

    private int RetainOuterFrameCapture(int captureTemp, TypeRef type)
    {
        if (Prune(type) is TypeRef.TFun function)
        {
            return RetainSuccessorClosureParameterCapture(captureTemp, function);
        }

        return EmitReferenceOrCopy(
            captureTemp,
            () => IsRetainedByReferenceOnly(Prune(type)) && !RetainsOuterFrameClosureHolder(type)
                ? captureTemp
                : EmitRuntimeManagedTcoDeepCopyByCopy(captureTemp, Prune(type), releaseAdtSourceChildren: false, sourceExpression: null));
    }
}

public sealed partial class Lowering
{
    // Labels of the reference-counted closures whose environment retained an enclosing function's
    // owner, and of those that stored one without a reference (a type the retain rule declines). A
    // curried call releasing such a closure as an intermediate stage keeps its dropper only when
    // every capture it lists is the environment's own.
    private readonly HashSet<string> _retainedOuterCaptureLabels = new(StringComparer.Ordinal);
    private readonly HashSet<string> _sharedOuterCaptureLabels = new(StringComparer.Ordinal);

    private void NoteOuterFrameCaptureOwnership(string label, IReadOnlyList<string> captures, LoweredValueRequest request)
    {
        if (!request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure))
        {
            NoteClosureOwnsEveryCapture(label, captures.All(capture => IsScalarCapture(capture) || IsTopLevelFunctionCapture(capture)));
            return;
        }

        bool retainsOrCopiesEveryCapture = true;
        bool ownsEveryCapture = true;
        foreach (string capture in captures)
        {
            OwnershipInfo? owned = LookupOwnedValue(capture);
            if (owned is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, Type: not null }
                || owned.FrameDepth >= _lambdaDepth)
            {
                bool ownedByEnvironment = IsScalarCapture(capture) || IsKeptCaptureOwned(capture, captures) || IsTakenOverStringCapture(owned) || IsArenaCaptureCopiedIntoEnvironment(capture, request) || IsMatchedPartRetainedByEnvironment(capture, request);
                retainsOrCopiesEveryCapture &= ownedByEnvironment;
                ownsEveryCapture &= ownedByEnvironment || IsTakenOverCompleteCapture(owned) || IsTopLevelFunctionCapture(capture) || IsEntryOwnedFunctionCapture(capture) || IsCopiedFunctionCapture(capture, request);
                continue;
            }

            TypeRef? partType = OuterFramePartType(capture, owned);
            bool retained = RetainsOuterFrameCapture(owned, partType, request) || (partType is not null && CanArenaReset(partType));
            retainsOrCopiesEveryCapture &= retained;
            ownsEveryCapture &= retained;
            if (retained)
            {
                _retainedOuterCaptureLabels.Add(label);
            }
            else
            {
                _sharedOuterCaptureLabels.Add(label);
            }
        }

        NoteClosureRetainsOrCopiesEveryCapture(label, retainsOrCopiesEveryCapture);
        NoteClosureOwnsEveryCapture(label, ownsEveryCapture);
    }

    // Whether a stage closure of this label owns every capture its dropper releases because it
    // retained the enclosing function's owners it read.
    private bool StageOwnsRetainedOuterCaptures(string label)
        => _retainedOuterCaptureLabels.Contains(label) && !_sharedOuterCaptureLabels.Contains(label);
}

public sealed partial class Lowering
{
    // The labels of the closures a curried call's first stageCount applications return, followed
    // from the callee's entry; null when the chain is not known that far. A dictionary entry's
    // first stage is the one closure the entry builds on the reference-counted heap.
    private List<string>? StageClosureLabels(Expr rootExpr, int stageCount, bool dictionaryEntry)
    {
        if (!TryResolveStageEntryLabel(rootExpr, out string label))
        {
            return null;
        }

        List<string> labels = new(stageCount);
        for (int stage = 0; stage < stageCount; stage++)
        {
            string? returned = stage == 0 && dictionaryEntry
                ? DictionaryEntryStageLabel(label)
                : TryGetStageReturnedClosureLabel(label, out string next) ? next : null;
            if (returned is null)
            {
                return null;
            }

            labels.Add(returned);
            label = returned;
        }

        return labels;
    }

    private string? DictionaryEntryStageLabel(string entryLabel)
    {
        IrFunction? entry = _funcs.Find(function => string.Equals(function.Label, entryLabel, StringComparison.Ordinal));
        List<string> built = entry is null
            ? []
            : [.. entry.Instructions.OfType<IrInst.MakeClosure>().Where(closure => closure.RuntimeManaged).Select(closure => closure.FuncLabel).Distinct(StringComparer.Ordinal)];
        return built.Count == 1 ? built[0] : null;
    }
}

public sealed partial class Lowering
{
    // A function a function body binds with a plain `let` is called through its local slot, whose
    // closure has a statically known code label. Recorded by the binding (its definition and slot),
    // it lets a curried call release the reference-counted stages that function builds, as it
    // does for a top-level or a local recursive function (GRC_NO_LOCALSTAGEENTRY).
    private readonly Dictionary<(TextSpan Definition, int Slot), string> _localStageEntryLabels = [];

    private void RegisterLocalStageEntryLabel(Expr.Let let, int slot, int valueTemp)
    {
        if (RegisterLocalStageEntryAlias(let, slot))
        {
            return;
        }

        if (_lambdaDepth == 0
            || let.Value is not Expr.Lambda
            || Environment.GetEnvironmentVariable("GRC_NO_LOCALSTAGEENTRY") is not null)
        {
            return;
        }

        string? label = DefinitionOf(valueTemp) switch
        {
            IrInst.MakeClosure closure => closure.FuncLabel,
            IrInst.MakeClosureStack closure => closure.FuncLabel,
            _ => null,
        };
        if (label is not null)
        {
            _localStageEntryLabels[(AstSpans.GetLetNameOrDefault(let), slot)] = label;
        }
    }

    private bool TryResolveLocalStageEntryLabel(Expr rootExpr, out string label)
    {
        label = "";
        int? slot = rootExpr is Expr.Var variable
            ? Lookup(variable.Name) switch
            {
                Binding.Local local => local.Slot,
                Binding.Scheme scheme => scheme.Slot,
                _ => null,
            }
            : null;
        if (slot is null || Lookup(((Expr.Var)rootExpr).Name)?.DefinitionSpan is not { } definition || !_localStageEntryLabels.TryGetValue((definition, slot.Value), out string? found))
        {
            return false;
        }

        label = found;
        return true;
    }
}

public sealed partial class Lowering
{
    // A local function's stages are released only when each stage the chain returns is known and
    // retained every enclosing owner it read: a stage that took one over without a reference (a type
    // the retain rule declines, or with the rule off) is built once per call, so releasing it after
    // every call would release that owner more than once.
    private bool LocalStageReleaseIsSound(Expr rootExpr, int stageCount, bool dictionaryEntry)
    {
        if (TryResolveKnownFunctionLabel(rootExpr, out _)
            || (rootExpr is Expr.Var variable && _appliedClosureOrigins.ContainsKey(variable.Name)))
        {
            return true;
        }

        return Environment.GetEnvironmentVariable("GRC_NO_OUTERFRAMECAPTURERETAIN") is null
            && StageClosureLabels(rootExpr, stageCount, dictionaryEntry) is { } labels
            && labels.TrueForAll(label => !_sharedOuterCaptureLabels.Contains(label));
    }
}
