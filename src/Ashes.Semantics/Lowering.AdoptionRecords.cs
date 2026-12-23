using Ashes.Frontend;

namespace Ashes.Semantics;

// Adoption records: the environment words that carry the adopting-parameter protocol's mode.
//
// A recording stage is a curried stage whose argument can be taken over: a take-over stage (its
// parameter is a general-contract value every later stage captures, and the chain's final stage
// normalizes its result) or a mode stage (the stage of an adopting function's type-variable
// parameter). The closure of every later stage of its chain carries one record word for it, after
// its captures: the recording stage stores 0 when it builds the next closure, each later stage copies
// the word into the closure it builds, and a caller that picks the owned mode stores 1 into the
// closure the recording stage returned (see the memory model's adopting-parameter contract).
//
// The records a chain carries are decided at its final stage, where the whole chain is on the stack
// of stages being lowered: the mode records when the final stage's body starts (the body reads its
// mode), the take-over records when it ends (once its result normalization is known). The closures of
// the stages are built afterwards, innermost first, as each stage's lowering finishes, so every
// creation site knows the records its closure carries. A stage reads a record of its own environment
// through a placeholder index, patched to the record's slot once its captures are final.
public sealed partial class Lowering
{
    private enum AdoptionRecordKind
    {
        TakeOver,
        Mode,
    }

    // One record a closure's environment carries: the recording stage it belongs to, that stage's
    // parameter, and what the record means.
    private sealed record AdoptionRecord(string HeadLabel, string Parameter, AdoptionRecordKind Kind);

    // A stage on the stack of lambdas being lowered.
    private sealed class AdoptionStageFrame
    {
        public required string Label { get; init; }

        public required Expr.Lambda Lambda { get; init; }

        public required TypeRef ParameterType { get; init; }

        public required IReadOnlyList<string> Captures { get; init; }

        public SourceFunctionOrigin? Source { get; init; }

        // The stage's position in its function's curried parameters, or -1 outside a chain that
        // starts at a source function.
        public int Ordinal { get; init; }

        // True when the stage is the body of the stage below it on the stack.
        public bool ContinuesChain { get; init; }

        // A stage whose closure may not carry a record: self-recursive, a recursive-group member,
        // a shared trait-method lambda, inside a coroutine body, or one without an environment.
        public bool CannotCarry { get; init; }

        // A stage that may not record: a shared trait-method lambda or inside a coroutine body.
        public bool CannotRecord { get; init; }

        // In a final stage: the owned modes its body reads, one per mode record it carries.
        public List<AdoptionMode> Modes { get; } = [];
    }

    private static bool AdoptionRecordsEnabled =>
        GenericAdoptionEnabled && Environment.GetEnvironmentVariable("GRC_NO_ADOPTIONRECORDS") is null;

    // The first placeholder environment index; placeholder k names _adoptionRecordPlaceholders[k].
    private const int AdoptionRecordPlaceholderBase = 1 << 28;

    private readonly List<AdoptionStageFrame> _adoptionStageStack = [];

    // The records the closure over each stage carries, in environment order after its captures.
    private readonly Dictionary<string, List<AdoptionRecord>> _adoptionRecordsByLabel = new(StringComparer.Ordinal);

    // The recording stages: the stages whose next closure holds a record they created.
    private readonly HashSet<string> _recordingStageLabels = new(StringComparer.Ordinal);

    // The records placeholder reads name, by placeholder number.
    private readonly List<AdoptionRecord> _adoptionRecordPlaceholders = [];

    private Dictionary<SourceFunctionOrigin, FunctionOwnershipSummary>? _ownershipSummariesByOrigin;

    private bool _claimedSharedTraitMethodLambda;

    private void PushAdoptionStage(
        Expr.Lambda lam,
        string label,
        TypeRef paramTy,
        IReadOnlyList<string> captures,
        bool selfOrGroup,
        IrFunctionOrigin origin)
    {
        AdoptionStageFrame? below = _adoptionStageStack.Count > 0 ? _adoptionStageStack[^1] : null;
        bool continuesChain = below is not null && ReferenceEquals(below.Lambda.Body, lam);
        int ordinal = origin.Kind == IrFunctionOriginKind.SourceFunction
            ? 0
            : continuesChain && below!.Ordinal >= 0 ? below.Ordinal + 1 : -1;
        bool cannotRecord = _claimedSharedTraitMethodLambda || _inCoroutineBody;
        _adoptionStageStack.Add(new AdoptionStageFrame
        {
            Label = label,
            Lambda = lam,
            ParameterType = paramTy,
            Captures = captures,
            Source = origin.Source,
            Ordinal = ordinal,
            ContinuesChain = continuesChain,
            CannotCarry = cannotRecord || selfOrGroup || captures.Count == 0,
            CannotRecord = cannotRecord,
        });
    }

    private void PopAdoptionStage()
    {
        if (_adoptionStageStack.Count > 0)
        {
            _adoptionStageStack.RemoveAt(_adoptionStageStack.Count - 1);
        }
    }

    // The stages of the chain ending at the top of the stack, outermost first: the top stage and every
    // stage below it it continues.
    private List<AdoptionStageFrame> CurrentAdoptionChain()
    {
        var chain = new List<AdoptionStageFrame>();
        for (int i = _adoptionStageStack.Count - 1; i >= 0; i--)
        {
            chain.Insert(0, _adoptionStageStack[i]);
            if (!_adoptionStageStack[i].ContinuesChain)
            {
                break;
            }
        }

        return chain;
    }

    private List<AdoptionRecord> AdoptionRecordsOf(string label)
    {
        if (!_adoptionRecordsByLabel.TryGetValue(label, out List<AdoptionRecord>? records))
        {
            records = [];
            _adoptionRecordsByLabel[label] = records;
        }

        return records;
    }

    /// <summary>
    /// At the start of a final stage's body: the mode records of the chain, one for each stage of it
    /// (other than the final one) whose parameter is an adoptable parameter of its function with a
    /// type-variable type, provided every stage after it can carry a record.
    /// </summary>
    private void DecideModeRecords()
    {
        if (!AdoptionRecordsEnabled || _adoptionStageStack.Count == 0)
        {
            return;
        }

        List<AdoptionStageFrame> chain = CurrentAdoptionChain();
        for (int head = 0; head < chain.Count - 1; head++)
        {
            AdoptionStageFrame stage = chain[head];
            if (stage.CannotRecord
                || stage.Ordinal < 0
                || Prune(stage.ParameterType) is not (TypeRef.TVar or TypeRef.TTypeParam)
                || !IsAdoptableStageParameter(stage)
                || !LaterStagesCanCarry(chain, head))
            {
                continue;
            }

            var record = new AdoptionRecord(stage.Label, stage.Lambda.ParamName, AdoptionRecordKind.Mode);
            AddChainRecord(chain, record);
            if (!chain[^1].Modes.Exists(mode => mode.Record == record))
            {
                chain[^1].Modes.Add(new AdoptionMode(record, AdoptionTrackedNames(stage), head, chain[0].Ordinal == 0 ? chain[0].Label : null, chain.Count));
            }
        }
    }

    /// <summary>
    /// At the end of a final stage's body: the take-over records of the chain, one for each stage of it
    /// whose parameter is a general-contract value captured by every later stage, when the final stage
    /// normalizes its result.
    /// </summary>
    private void DecideTakeOverRecords()
    {
        if (!AdoptionRecordsEnabled || _adoptionStageStack.Count == 0)
        {
            return;
        }

        List<AdoptionStageFrame> chain = CurrentAdoptionChain();
        AdoptionStageFrame final = chain[^1];
        if (!_generalRcOwnedResultLabels.Contains(final.Label))
        {
            return;
        }

        for (int head = 0; head < chain.Count - 1; head++)
        {
            AdoptionStageFrame stage = chain[head];
            string parameter = stage.Lambda.ParamName;
            if (stage.CannotRecord
                || !IsGeneralRcValueType(Prune(stage.ParameterType))
                || !LaterStagesCanCarry(chain, head)
                || !LaterStagesCapture(chain, head, parameter))
            {
                continue;
            }

            AddChainRecord(chain, new AdoptionRecord(stage.Label, parameter, AdoptionRecordKind.TakeOver));
            EmitTakeOverRelease(final, stage);
        }
    }

    private static bool TakeOverReleaseEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_TAKEOVERRELEASE") is null;

    /// <summary>
    /// In a final stage, once its result holds references of its own: when the record of the take-over
    /// stage <paramref name="head"/> is 1, the caller handed that stage's argument over, so the final
    /// stage, which knows its type, releases the captured value once.
    /// </summary>
    private void EmitTakeOverRelease(AdoptionStageFrame final, AdoptionStageFrame head)
    {
        int captureIndex = final.Captures.ToList().IndexOf(head.Lambda.ParamName);
        if (!TakeOverReleaseEnabled || captureIndex < 0)
        {
            return;
        }

        var record = new AdoptionRecord(head.Label, head.Lambda.ParamName, AdoptionRecordKind.TakeOver);
        string skipLabel = NewLabel("adoption_record_not_taken_over");
        int recordTemp = NewTemp();
        Emit(new IrInst.LoadEnv(recordTemp, AdoptionRecordPlaceholder(final.Label, record)));
        Emit(new IrInst.JumpIfFalse(recordTemp, skipLabel));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadEnv(valueTemp, captureIndex));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, skipLabel));
        EmitRuntimeManagedChildDrop(valueTemp, Prune(head.ParameterType));
        Emit(new IrInst.Label(skipLabel));
    }

    private static bool LaterStagesCanCarry(List<AdoptionStageFrame> chain, int head)
    {
        for (int i = head + 1; i < chain.Count; i++)
        {
            if (chain[i].CannotCarry)
            {
                return false;
            }
        }

        return true;
    }

    private static bool LaterStagesCapture(List<AdoptionStageFrame> chain, int head, string parameter)
    {
        for (int i = head + 1; i < chain.Count; i++)
        {
            if (string.Equals(chain[i].Lambda.ParamName, parameter, StringComparison.Ordinal)
                || !chain[i].Captures.Contains(parameter, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // Adds a record to the final stage of the chain, keeping the records in the order of their
    // recording stages along the chain, so the record a stage creates is the last word of the
    // environment it builds.
    private void AddChainRecord(List<AdoptionStageFrame> chain, AdoptionRecord record)
    {
        List<AdoptionRecord> records = AdoptionRecordsOf(chain[^1].Label);
        if (records.Contains(record))
        {
            return;
        }

        records.Add(record);
        records.Sort((left, right) =>
            chain.FindIndex(stage => string.Equals(stage.Label, left.HeadLabel, StringComparison.Ordinal))
                .CompareTo(chain.FindIndex(stage => string.Equals(stage.Label, right.HeadLabel, StringComparison.Ordinal))));
        _recordingStageLabels.Add(record.HeadLabel);
    }

    // Whether the stage's parameter is an adoptable parameter of the function its chain belongs to.
    private bool IsAdoptableStageParameter(AdoptionStageFrame stage)
    {
        if (stage.Source is not { } source)
        {
            return false;
        }

        _ownershipSummariesByOrigin ??= _ownershipSummaries.Values
            .GroupBy(summary => summary.Origin)
            .ToDictionary(group => group.Key, group => group.First());
        return _ownershipSummariesByOrigin.TryGetValue(source, out FunctionOwnershipSummary? summary)
            && stage.Ordinal < summary.Parameters.Count
            && string.Equals(summary.Parameters[stage.Ordinal], stage.Lambda.ParamName, StringComparison.Ordinal)
            && summary.GetAdoptableParameter(stage.Ordinal) is not null;
    }

    /// <summary>
    /// The environment index a stage's body reads its record for <paramref name="record"/> from, a
    /// placeholder until the stage's captures are final.
    /// </summary>
    private int AdoptionRecordPlaceholder(string label, AdoptionRecord record)
    {
        List<AdoptionRecord> records = AdoptionRecordsOf(label);
        if (!records.Contains(record))
        {
            records.Add(record);
        }

        int id = _adoptionRecordPlaceholders.IndexOf(record);
        if (id < 0)
        {
            id = _adoptionRecordPlaceholders.Count;
            _adoptionRecordPlaceholders.Add(record);
        }

        return AdoptionRecordPlaceholderBase + id;
    }


    // The first placeholder byte offset of a store into a record of a closure over this function;
    // placeholder offset base + 8k names _adoptionRecordPlaceholders[k].
    private const int AdoptionRecordStorePlaceholderBase = 1 << 30;

    private int AdoptionRecordStorePlaceholder(string label, AdoptionRecord record)
        => AdoptionRecordStorePlaceholderBase + ((AdoptionRecordPlaceholder(label, record) - AdoptionRecordPlaceholderBase) * 8);
    private static bool IsAdoptionRecordPlaceholder(int index) => index >= AdoptionRecordPlaceholderBase;

    // Patches a finished stage's record reads to the slots after its final captures.
    private void PatchAdoptionRecordReads(IrFunction function, string label, int captureCount)
    {
        if (!_adoptionRecordsByLabel.TryGetValue(label, out List<AdoptionRecord>? records))
        {
            return;
        }

        for (int i = 0; i < function.Instructions.Count; i++)
        {
            if (function.Instructions[i] is IrInst.LoadEnv loadEnv && IsAdoptionRecordPlaceholder(loadEnv.Index))
            {
                AdoptionRecord record = _adoptionRecordPlaceholders[loadEnv.Index - AdoptionRecordPlaceholderBase];
                function.Instructions[i] = loadEnv with { Index = captureCount + records.IndexOf(record) };
            }
            else if (function.Instructions[i] is IrInst.StoreMemOffset { OffsetBytes: >= AdoptionRecordStorePlaceholderBase } store)
            {
                AdoptionRecord record = _adoptionRecordPlaceholders[(store.OffsetBytes - AdoptionRecordStorePlaceholderBase) / 8];
                function.Instructions[i] = store with { OffsetBytes = (captureCount + records.IndexOf(record)) * 8 };
            }
        }
    }

    /// <summary>
    /// At the creation site of the closure over <paramref name="label"/>, in the enclosing stage: grows
    /// its environment by the records it carries and stores each one, 0 for a record the enclosing
    /// stage creates and the enclosing stage's own record word otherwise. Returns the number of record
    /// words.
    /// </summary>
    private int EmitAdoptionRecordStores(string label, int envPtrTemp, int captureAllocIndex, int captureCount)
    {
        if (!_adoptionRecordsByLabel.TryGetValue(label, out List<AdoptionRecord>? records) || records.Count == 0)
        {
            return 0;
        }

        if (captureAllocIndex < 0 || _adoptionStageStack.Count == 0)
        {
            throw new InvalidOperationException($"Closure {label} carries adoption records without an environment to hold them.");
        }

        _inst[captureAllocIndex] = _inst[captureAllocIndex] switch
        {
            IrInst.Alloc alloc => alloc with { SizeBytes = (captureCount + records.Count) * 8 },
            IrInst.AllocStack allocStack => allocStack with { SizeBytes = (captureCount + records.Count) * 8 },
            var other => throw new InvalidOperationException($"Closure {label} has no environment allocation: {other}"),
        };

        string enclosing = _adoptionStageStack[^1].Label;
        for (int j = 0; j < records.Count; j++)
        {
            int valueTemp = NewTemp();
            if (string.Equals(records[j].HeadLabel, enclosing, StringComparison.Ordinal))
            {
                Emit(new IrInst.LoadConstInt(valueTemp, 0));
            }
            else
            {
                Emit(new IrInst.LoadEnv(valueTemp, AdoptionRecordPlaceholder(enclosing, records[j])));
            }

            Emit(new IrInst.StoreMemOffset(envPtrTemp, (captureCount + j) * 8, valueTemp));
        }

        return records.Count;
    }

    // The environment offsets of the record words of a closure over label with the given captures.
    private IReadOnlyList<int> AdoptionRecordOffsets(string label, int captureCount)
        => _adoptionRecordsByLabel.TryGetValue(label, out List<AdoptionRecord>? records)
            ? [.. Enumerable.Range(captureCount, records.Count).Select(index => index * 8)]
            : [];

    private static bool StageTakeOverBitEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_STAGETAKEOVERBIT") is null;

    private Dictionary<string, IrFunction>? _adoptionFunctionsByLabel;
    private int _adoptionFunctionsIndexedCount;

    /// <summary>
    /// Whether a call of the closure over <paramref name="label"/> returns a closure freshly made by
    /// that call whose last environment word is an adoption record for the argument passed: a
    /// recording stage whose every return is its next closure's construction, or a stage that returns
    /// its own argument's application of such a stage. Closure bit 59 is set exactly on these.
    /// </summary>
    private bool StageTakesOverHandedArgument(string label)
    {
        if (!StageTakeOverBitEnabled || !AdoptionRecordsEnabled)
        {
            return false;
        }

        if (_adoptionFunctionsByLabel is null
            || _adoptionFunctionsIndexedCount != _funcs.Count)
        {
            // Functions lowered since the last lookup are indexed again.
            _adoptionFunctionsByLabel = _funcs.GroupBy(function => function.Label, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            _adoptionFunctionsIndexedCount = _funcs.Count;
        }

        return _adoptionFunctionsByLabel.TryGetValue(label, out IrFunction? function)
            && (_recordingStageLabels.Contains(label)
                ? ReturnsFreshRecordClosure(function, label)
                : ReturnsArgumentAppliedToRecordingStage(function));
    }

    private bool ReturnsFreshRecordClosure(IrFunction function, string label)
    {
        if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel)
            || !_adoptionRecordsByLabel.TryGetValue(nextLabel, out List<AdoptionRecord>? records)
            || records.Count == 0
            || !string.Equals(records[^1].HeadLabel, label, StringComparison.Ordinal))
        {
            return false;
        }

        return EveryReturnIs(function, (instructions, source) => instructions.LastOrDefault(instruction => DefinesTemp(instruction, source)) switch
        {
            IrInst.MakeClosure closure => string.Equals(closure.FuncLabel, nextLabel, StringComparison.Ordinal),
            IrInst.MakeClosureStack closure => string.Equals(closure.FuncLabel, nextLabel, StringComparison.Ordinal),
            _ => false,
        });
    }

    // A stage returning the application of a fresh-record stage to its own argument: the call builds
    // the record closure, so the closure returned is fresh.
    private bool ReturnsArgumentAppliedToRecordingStage(IrFunction function)
        => EveryReturnIs(function, (instructions, source) =>
        {
            IrInst? call = StageCallHandedOn(instructions, source);
            (int argument, string? callee) = call switch
            {
                IrInst.CallKnown known => (known.ArgTemp, known.FuncLabel),
                IrInst.CallClosure closure => (closure.ArgTemp, MadeClosureLabel(instructions, closure.ClosureTemp, depth: 0)),
                _ => (-1, null),
            };
            return callee is not null
                && _recordingStageLabels.Contains(callee)
                && instructions.LastOrDefault(instruction => DefinesTemp(instruction, argument)) is IrInst.LoadLocal { Slot: 1 }
                && _adoptionFunctionsByLabel!.TryGetValue(callee, out IrFunction? recording)
                && ReturnsFreshRecordClosure(recording, callee);
        });

    // The call whose closure a stage returns: as it is, or through the slot a return that may hand the
    // closure over keeps it in, every store of which is the call's closure or its counted copy
    // (`foldLeft folder state = go(state)`, asked for the owners behind the closure). A copy is as
    // fresh as the closure, and its environment ends in the same record word. Taken for another
    // closure, the caller's argument was not recorded as handed over, and it retained the result
    // it owned already (GRC_NO_STAGECALLTHROUGHSLOT).
    private static IrInst? StageCallHandedOn(List<IrInst> instructions, int source)
    {
        IrInst? definition = instructions.LastOrDefault(instruction => DefinesTemp(instruction, source));
        if (definition is not IrInst.LoadLocal { Slot: > 1 } load
            || Environment.GetEnvironmentVariable("GRC_NO_STAGECALLTHROUGHSLOT") is not null)
        {
            return definition;
        }

        HashSet<int> closures = [.. instructions.OfType<IrInst.StoreLocal>()
            .Where(store => store.Slot == load.Slot)
            .Select(store => instructions.OfType<IrInst.CopyOutClosure>().LastOrDefault(copy => copy.DestTemp == store.Source)?.SrcTemp ?? store.Source)];
        return closures.Count == 1
            ? instructions.LastOrDefault(instruction => DefinesTemp(instruction, closures.Single()))
            : definition;
    }

    // The label of the closure a temp holds when it is made in this function: by a MakeClosure, read
    // back from a local stored exactly once, or borrowed.
    private static string? MadeClosureLabel(List<IrInst> instructions, int temp, int depth)
    {
        if (depth > 8)
        {
            return null;
        }

        switch (instructions.LastOrDefault(instruction => DefinesTemp(instruction, temp)))
        {
            case IrInst.MakeClosure make:
                return make.FuncLabel;
            case IrInst.Borrow borrow:
                return MadeClosureLabel(instructions, borrow.SourceTemp, depth + 1);
            case IrInst.LoadLocal load:
                List<IrInst.StoreLocal> stores = [.. instructions.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot)];
                return stores.Count == 1 ? MadeClosureLabel(instructions, stores[0].Source, depth + 1) : null;
            default:
                return null;
        }
    }

    private static bool EveryReturnIs(IrFunction function, Func<List<IrInst>, int, bool> matches)
    {
        bool sawReturn = false;
        foreach (IrInst instruction in function.Instructions)
        {
            if (instruction is IrInst.Return ret)
            {
                sawReturn = true;
                if (!matches(function.Instructions, ret.Source))
                {
                    return false;
                }
            }
        }

        return sawReturn;
    }

    private static bool DefinesTemp(IrInst instruction, int temp)
        => instruction switch
        {
            IrInst.MakeClosure closure => closure.Target == temp,
            IrInst.MakeClosureStack closure => closure.Target == temp,
            IrInst.CallKnown call => call.Target == temp,
            IrInst.CallClosure call => call.Target == temp,
            IrInst.LoadLocal load => load.Target == temp,
            IrInst.LoadEnv load => load.Target == temp,
            IrInst.Borrow borrow => borrow.Target == temp,
            _ => false,
        };

    private IrInst MarkStageTakeOver(IrInst instruction)
        => instruction switch
        {
            IrInst.MakeClosure closure when StageTakesOverHandedArgument(closure.FuncLabel) =>
                closure with { TakesOverHandedArgument = true },
            IrInst.MakeClosureStack closure when StageTakesOverHandedArgument(closure.FuncLabel) =>
                closure with { TakesOverHandedArgument = true },
            _ => instruction,
        };
}

public sealed partial class Lowering
{
    // The value a stage returns: its result under a caller's arena request, after which a final
    // stage's take-over records are decided.
    private int LowerLambdaCoreFinishStageResult(Expr.Lambda lam, int bodyTemp, TypeRef bodyType, bool bodyRuntimeManaged)
    {
        int resultTemp = LowerLambdaCoreNormalizeRequestedArenaResult(bodyTemp, bodyType, bodyRuntimeManaged);
        if (lam.Body is not Expr.Lambda)
        {
            DecideTakeOverRecords();
        }

        return resultTemp;
    }
}
