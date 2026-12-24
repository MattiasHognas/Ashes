using Ashes.Frontend;

namespace Ashes.Semantics;

// Which function types may be held by reference-counted data (a list cell head, a record,
// constructor or tuple field, an accumulator a loop promotes). A reference-counted value holds only
// reference-counted or immortal parts, never an arena pointer, so a closure entering such data is
// copied onto the reference-counted heap through its environment normalizer; that copy owns every
// capture only for a closure carrying the environment-owned-when-copied bit. The decision is static
// and per function type: a type is admitted when no closure label the program's reachable code
// makes whose type can be that type lacks the bit, so every closure value of an admitted type carries it, and a type
// that is not admitted keeps its data in the arena.
//
// The labels are only known once the program is lowered, and whether a label covers its captures
// depends on the decisions (a captured list of closures is copied only when their type is
// admitted). So the program is lowered with every function type kept out; when that lowering asked
// about a function type, its labels decide the admissions (a greatest fixpoint over the captured
// closures' types), and the program is lowered again with them. The second lowering checks its own
// labels against the admissions it used, and the first lowering's program is kept when they differ.
public sealed partial class Lowering
{
    private sealed record ClosureLabelFact(string Label, TypeRef? Type, IReadOnlyList<TypeRef>? CoveredIf);

    // Admissions decided from a previous lowering's labels; null in a first lowering, which admits nothing.
    private IReadOnlyList<ClosureLabelFact>? _closureLabelFacts;
    private readonly Dictionary<string, TypeRef> _closureLabelTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<TypeRef>?> _closureLabelCoverage = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<TypeRef>> _closureLabelCapturedFunctionTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _closureDataAdmissibleByType = new(StringComparer.Ordinal);
    private readonly HashSet<string> _closureDataAdmissionInProgress = new(StringComparer.Ordinal);
    private readonly List<TypeRef> _closureDataAdmittedTypes = [];
    private bool _closureDataQueried;
    private Lowering? _closureDataRelowering;

    private static bool ClosureDataGateEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREDATA") is null;

    private void RecordClosureLabelType(string label, TypeRef type)
    {
        _closureLabelTypes[label] = type;
    }

    // Whether the label's normalizer would copy every capture once the function types listed are
    // admitted: null when some capture can never be copied (a type variable, a resource, a capture
    // the closure shares with its own recursive self).
    private List<TypeRef>? ClosureCoverageDependencies(string closureLabel, IReadOnlyList<string> captures)
    {
        List<TypeRef> dependencies = [];
        _closureLabelLetLiteralCaptures.Remove(closureLabel);
        RecordClosureCaptureTypes(closureLabel, captures);
        foreach (string name in captures)
        {
            if (IsCaptureCoveredByKeeper(name, captures))
            {
                continue;
            }

            if (Lookup(name) is not { } binding
                || (binding is Binding.Self && !IsOwnNameBesideKeeper(binding, captures))
                || LookupOwnedValue(name) is { IsResource: true } or { IsResourceBearing: true }
                || _traitDictionaryParameterMetadata.ContainsKey(name) && Prune(binding.Type) is TypeRef.TTuple)
            {
                return null;
            }

            TypeRef type = CapturedClosureType(name, binding);
            if (IsStaticFunctionCapture(name, binding, type))
            {
                continue;
            }

            if (LetLiteralCaptureDefinition(binding, type) is { } definition)
            {
                NoteLetLiteralCaptureDependency(closureLabel, definition, type);
            }
            else if (type is TypeRef.TFun)
            {
                dependencies.Add(type);
            }
            else if (type is TypeRef.TList { Element: var element } && Prune(element) is TypeRef.TFun elementFunction && ListCaptureNormalizeEnabled)
            {
                dependencies.Add(elementFunction);
            }
            else if (type is TypeRef.TTuple tuple && TryAddClosureTupleCaptureDependencies(tuple, dependencies)
                || type is TypeRef.TNamedType holder && TryAddClosureHolderCaptureDependencies(holder, dependencies))
            {
                continue;
            }
            else if (!CanRuntimeNormalizeClosureCapture(type) && !IsContractClosureCapture(type))
            {
                return null;
            }
        }

        return dependencies;
    }

    // A captured tuple holding closures (`given (u) -> run2(p)` over `p: (Unit -> Str, Unit -> Str)`):
    // once its function types are admitted the tuple is counted data, so the normalizer copies it
    // whole, each closure through its own normalizer. Its other elements must be copyable as they
    // are (GRC_NO_CLOSURETUPLECAPTURE: such a capture declines the label, and with it its type).
    private bool TryAddClosureTupleCaptureDependencies(TypeRef.TTuple tuple, List<TypeRef> dependencies)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSURETUPLECAPTURE") is not null
            || !ClosureTupleElementEnabled
            || !TupleHoldsClosure(tuple))
        {
            return false;
        }

        List<TypeRef> functions = [];
        foreach (TypeRef element in tuple.Elements)
        {
            TypeRef pruned = Prune(element);
            if (pruned is TypeRef.TFun)
            {
                functions.Add(pruned);
            }
            else if (pruned is TypeRef.TTuple inner && TupleHoldsClosure(inner))
            {
                if (!TryAddClosureTupleCaptureDependencies(inner, functions))
                {
                    return false;
                }
            }
            else if (!CanArenaReset(pruned) && !CanRuntimeNormalizeClosureCapture(pruned))
            {
                return false;
            }
        }

        dependencies.AddRange(functions);
        return true;
    }

    // A captured constructor holding closures (`given (k) -> run(a)(k)` over `a: Action(Int -> Int)`)
    // is counted data as such a tuple is, once its function types are admitted: copied by its live
    // constructor, each closure through its own normalizer (GRC_NO_CLOSUREHOLDERPARTCAPTURE).
    private bool TryAddClosureHolderCaptureDependencies(TypeRef.TNamedType holder, List<TypeRef> dependencies)
    {
        if (!ClosureHolderCaptureEnabled || HasFreeTypeVariables(holder) || !HoldsClosurePart(holder, 0) || !HasReleasedParts(holder, 0))
        {
            return false;
        }

        AddFunctionPartTypes(holder, dependencies, new HashSet<string>(StringComparer.Ordinal));
        return true;
    }

    // Each named type's functions once, however many fields name it.
    private void AddFunctionPartTypes(TypeRef type, List<TypeRef> functions, HashSet<string> collected)
    {
        switch (Prune(type))
        {
            case TypeRef.TFun function:
                functions.Add(function);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    AddFunctionPartTypes(element, functions, collected);
                }

                break;
            case TypeRef.TList list:
                AddFunctionPartTypes(list.Element, functions, collected);
                break;
            case TypeRef.TNamedType named when collected.Add(Pretty(named)):
                foreach (TypeRef field in ConstructorFieldTypes(named))
                {
                    AddFunctionPartTypes(field, functions, collected);
                }

                break;
        }
    }

    private static bool ReachableClosureGateEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_REACHABLECLOSUREGATE") is null;

    // The functions that can run: the entry point and what it reaches, with the reachability the
    // image is pruned by. Every top-level binding of an imported module is lowered, so a function the
    // program never names still makes its closures in the lowered program; they are no closure values
    // of the program, and a declining one among them would decide the admissions of every function
    // type it can be. Each lowering judges its own program, so the second lowering's check sees every
    // label its own reachable code makes, including any the first lowering could not reach.
    private static IEnumerable<IrFunction> FunctionsThatCanRun(IrProgram program)
    {
        if (!ReachableClosureGateEnabled)
        {
            return program.Functions.Prepend(program.EntryFunction);
        }

        (IrFunction entry, HashSet<string> reachable) = IrOptimizer.ReachableFunctions(program, throughAliases: true);
        return program.Functions.Where(function => reachable.Contains(function.Label)).Prepend(entry);
    }

    // Every closure label the program's reachable code makes with a non-empty environment, except
    // the compiler's own copy and drop helpers, which are never values of a source function type,
    // and the labels whose closures are only ever called.
    private List<ClosureLabelFact> CollectClosureLabelFacts(IrProgram program, Func<string, bool>? covered = null)
    {
        List<ClosureLabelFact> facts = [];
        HashSet<string> seen = CollectNeverAppliedGenericLabels(program);
        seen.UnionWith(CollectCalleeOnlyClosureLabels(program));
        seen.UnionWith(CollectResourceStageLabels(program));
        foreach (IrFunction function in FunctionsThatCanRun(program))
        {
            foreach (IrInst instruction in function.Instructions)
            {
                (string? label, int size) = instruction switch
                {
                    IrInst.MakeClosure make => (make.FuncLabel, make.EnvSizeBytes),
                    IrInst.MakeClosureStack stack => (stack.FuncLabel, stack.EnvSizeBytes),
                    _ => (null, 0),
                };
                if (label is null || size == 0 || label.StartsWith("__", StringComparison.Ordinal) || !seen.Add(label))
                {
                    continue;
                }

                TypeRef? type = _closureLabelTypes.TryGetValue(label, out TypeRef? recorded) ? ResolveTypeDeep(recorded) : null;
                IReadOnlyList<TypeRef>? coveredIf = covered is not null
                    ? covered(label) ? [] : null
                    : _closureLabelCoverage.TryGetValue(label, out List<TypeRef>? dependencies) && dependencies is not null
                        ? [.. dependencies.Concat(UnsoundLetLiteralCaptureTypes(label)).Select(ResolveTypeDeep)]
                        : null;
                facts.Add(new ClosureLabelFact(label, type, coveredIf));
            }
        }

        return facts;
    }

    /// <summary>
    /// True when reference-counted data may hold closures of this function type: every closure of
    /// the type the program can make carries the environment-owned-when-copied bit.
    /// </summary>
    private bool IsClosureDataAdmissible(TypeRef type)
    {
        bool function = Prune(type) is TypeRef.TFun;
        _closureDataQueried |= function && ClosureDataGateEnabled;
        return function && IsClosureTypeAdmitted(type);
    }

    // The admission itself, for a captured closure's type: asking it does not call for a second lowering.
    private bool IsClosureTypeAdmitted(TypeRef type)
        => ClosureDataGateEnabled
            && _closureLabelFacts is { } facts
            && ResolveTypeDeep(type) is TypeRef.TFun resolved
            && !ValueTypeRemainsAbstract(resolved)
            && IsAdmittedByFacts(resolved, facts);

    // The admission of a closure another closure captures, whose own copy then owns it: the
    // dictionary a constrained function's applied closure captures has its function's open type
    // (`a -> a -> a`), judged like a closed one by MayJudgeClosureTypeByFacts.
    private bool IsCapturedClosureTypeAdmitted(TypeRef type)
        => ClosureDataGateEnabled
            && _closureLabelFacts is { } facts
            && ResolveTypeDeep(type) is TypeRef.TFun resolved
            && MayJudgeClosureTypeByFacts(resolved)
            && IsAdmittedByFacts(resolved, facts)
            && NoteOpenTypeAdmittedByUnification(resolved);

    // The counted closures it admits reach a stage result copy that takes an owned slot's reference
    // only by the slot move (MoveParkedClosureSlotsHeldByResult), so switching that off switches this off.
    private static bool AbstractClosureTypeAdmissionEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ABSTRACTCAPTUREDCLOSUREADMISSION") is null
            && Environment.GetEnvironmentVariable("GRC_NO_OWNEDCLOSURESLOTMOVEDTORESULT") is null;

    // The dictionary a counted closure captures, or a method projected out of it (the closure a
    // constrained function's evidence application makes, `pairUp` applied to Add's dictionary):
    // admitted at its open type, the closure is counted data a retain may share, so the closure
    // owns a counted copy of the dictionary, released by its dropper, rather than pointing into the
    // arena the dictionary was built in, which a let's admitted result copy retained across its
    // reclaim (switched off with GRC_NO_ABSTRACTCAPTUREDCLOSUREADMISSION).
    private TypeRef? CountedClosureDictionaryCaptureType(string capture, LoweredValueRequest request)
        => AbstractClosureTypeAdmissionEnabled
            && ClosureDataGateEnabled
            && _closureLabelFacts is not null
            && request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && (_traitDictionaryParameterMetadata.ContainsKey(capture) || capture.StartsWith("__trait_", StringComparison.Ordinal))
            && LookupOwnedValue(capture) is null
            && Lookup(capture) is { } binding
            && Prune(binding.Type) is TypeRef.TFun dictionaryType
                ? dictionaryType
                : null;

    // A captured function type whose variables are still open is judged like a closed one:
    // ClosureTypeMayBe lets each variable stand for any type, so the type is admitted only when
    // every label that could be any of its instances carries the bit.
    private bool MayJudgeClosureTypeByFacts(TypeRef.TFun resolved)
        => AbstractClosureTypeAdmissionEnabled || !ValueTypeRemainsAbstract(resolved);

    private bool IsAdmittedByFacts(TypeRef.TFun resolved, IReadOnlyList<ClosureLabelFact> facts)
    {
        string key = Pretty(resolved);
        if (_closureDataAdmissibleByType.TryGetValue(key, out bool cached))
        {
            return cached;
        }

        if (!_closureDataAdmissionInProgress.Add(key))
        {
            return true;
        }

        bool admissible = facts.All(fact => fact.Type is { } labelType && !MayMeetJudgedType(labelType, resolved, key)
            || fact.CoveredIf is { } dependencies
                && dependencies.All(dependency => dependency is TypeRef.TFun function && MayJudgeClosureTypeByFacts(function) && IsAdmittedByFacts(function, facts)));
        _closureDataAdmissionInProgress.Remove(key);
        if (_closureDataAdmissionInProgress.Count == 0)
        {
            _closureDataAdmissibleByType[key] = admissible;
            if (admissible)
            {
                _closureDataAdmittedTypes.Add(resolved);
            }
            else if (Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null)
            {
                ClosureLabelFact? blocking = facts.FirstOrDefault(fact => (fact.Type is null || ClosureTypesMayMeet(fact.Type, resolved)) && fact.CoveredIf is null);
                Console.Error.WriteLine($"closure-data declined: {key} by {blocking?.Label ?? "a captured closure type"} {(blocking?.Type is { } blockingType ? Pretty(blockingType) : "?")}");
            }
        }

        return admissible;
    }

    // The first lowering's program, or a further lowering's when the first asked about a function
    // type and the second's labels agree with the admissions it used.
    private IrProgram LowerWithClosureDataAdmissions(Program program, Func<Lowering> createRelowering)
    {
        // The first lowering's program is held only by the call below, so once a relowering is
        // accepted this frame no longer keeps that program reachable while further lowerings run.
        (Lowering? Lowering, IrProgram Program) outcome = LowerOnceThenWithClosureDataAdmissions(program, createRelowering, out List<ClosureLabelFact> facts);
        if (outcome.Lowering is not { } relowering)
        {
            return outcome.Program;
        }

        (Lowering Lowering, IrProgram Program) accepted = (relowering, outcome.Program);

        // A let whose literal captures a let the accepted lowering relied on may be sound by that
        // lowering's labels; a further lowering relies on it too, and is kept when its own labels
        // agree, the accepted one otherwise.
        for (int lowering = 2; LetLiteralFixpointEnabled && lowering < MaxLetLiteralLowerings && FitsLetLiteralFixpointBudget(accepted.Program); lowering++)
        {
            HashSet<LetLiteralKey> grown = accepted.Lowering.SoundLetLiterals();
            if (!accepted.Lowering._queriedLetLiterals.Any(let => grown.Contains(let) && !accepted.Lowering._reliedLetLiterals.Contains(let))
                || Relower(program, facts, grown, createRelowering) is not { } next)
            {
                break;
            }

            accepted = next;
        }

        _closureDataRelowering = accepted.Lowering;
        return accepted.Program;
    }

    // The first lowering's program with no relowering, or the second lowering and its program when
    // the first asked about a function type and the second agrees with the admissions it used.
    private (Lowering? Lowering, IrProgram Program) LowerOnceThenWithClosureDataAdmissions(
        Program program,
        Func<Lowering> createRelowering,
        out List<ClosureLabelFact> facts)
    {
        IrProgram first = LowerProgramOnce(program);
        facts = [];
        HashSet<LetLiteralKey> soundLetLiterals = _queriedLetLiterals.Count > 0 ? SoundLetLiterals() : [];
        if (!_closureDataQueried
            || _closureLabelFacts is not null
            || _diag.StructuredErrors.Count > 0
            || _collectInferredTraitElaboration
            || _isTraitValidationSubpass)
        {
            return (null, first);
        }

        facts = CollectClosureLabelFacts(first);
        return RelowerWithAdmissions(program, first, facts, soundLetLiterals, createRelowering)
            ?? RelowerRefusingOpenCaptures(program, first, facts, soundLetLiterals, createRelowering)
            ?? RelowerWithLetLiteralsAlone(program, first, facts, soundLetLiterals, createRelowering)
            ?? (null, first);
    }

    private (Lowering? Lowering, IrProgram Program)? RelowerWithAdmissions(
        Program program,
        IrProgram first,
        List<ClosureLabelFact> facts,
        HashSet<LetLiteralKey> soundLetLiterals,
        Func<Lowering> createRelowering)
        => Relower(program, facts, soundLetLiterals, createRelowering) is { } accepted
            && !GainsNothingFromOpenCaptureCopiers(first, accepted)
            && (accepted.Lowering.ReliedOnTheGate() || OwnInstructionCount(accepted.Program) != OwnInstructionCount(first))
                ? accepted
                : null;

    private bool ReliedOnTheGate()
        => _closureDataAdmittedTypes.Count > 0 || _reliedLetLiterals.Count > 0 || _reliedOnDeclinedClosureType;

    // Whether a captured closure of an open type is refused a normalizer (ClassifyClosureNormalizerCapture).
    private bool _refusesOpenCaptures;

    // Whether the last lowering's admissions of closed types hold without the closures that copy a
    // captured closure of an open type.
    private bool _mayAgreeWithoutOpenCaptures;

    private bool CopiedOpenCaptures()
        => _openCaptureCopierLabels.Count > 0 && Environment.GetEnvironmentVariable("GRC_NO_OPENCAPTURERETRY") is null;

    // A captured closure of an open type (`a -> a`) answered by the admissions is not asked for as a
    // let literal, and its open type is one more a closure without the bit can meet. A lowering
    // rejected with such answers is made once more without them, where the admissions left can hold on
    // their own; where they cannot, the lets the captures are bound to are tried alone
    // (GRC_NO_OPENCAPTURERETRY).
    private (Lowering? Lowering, IrProgram Program)? RelowerRefusingOpenCaptures(
        Program program,
        IrProgram first,
        List<ClosureLabelFact> facts,
        HashSet<LetLiteralKey> soundLetLiterals,
        Func<Lowering> createRelowering)
    {
        if (!_mayAgreeWithoutOpenCaptures || !FitsLetLiteralFixpointBudget(first))
        {
            return null;
        }

        _refusesOpenCaptures = true;
        return RelowerWithAdmissions(program, first, facts, soundLetLiterals, createRelowering);
    }

    // A lowering with the first lowering's label facts and the lets found sound, when its labels
    // agree with the admissions and the lets it relied on.
    private (Lowering Lowering, IrProgram Program)? Relower(
        Program program,
        List<ClosureLabelFact> facts,
        HashSet<LetLiteralKey> soundLetLiterals,
        Func<Lowering> createRelowering)
    {
        Lowering relowering = createRelowering();
        relowering._closureLabelFacts = facts;
        relowering._soundLetLiterals = soundLetLiterals;
        relowering._unifiesOpenClosureTypes = _unifiesOpenClosureTypes;
        relowering._refusesOpenCaptures = _refusesOpenCaptures;
        IrProgram second = relowering.Lower(program);
        _mayAgreeWithoutOpenCaptures = relowering.CopiedOpenCaptures()
            && relowering.AgreesWithClosureDataAdmissions(second, relowering._openCaptureCopierLabels, closedTypesOnly: true);
        if (Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null)
        {
            Console.Error.WriteLine($"closure-data admitted: {string.Join("; ", relowering._closureDataAdmittedTypes.Select(Pretty))}");
            Console.Error.WriteLine($"closure-data let literals: relied {string.Join(" ", relowering._reliedLetLiterals.Select(let => let.Name))}; unsound {string.Join(" ", _letLiteralClosureLabels.Keys.Where(let => !soundLetLiterals.Contains(let) && !let.Name.StartsWith("Ashes_", StringComparison.Ordinal)).Select(let => let.Name))}");
        }

        bool reliedBesideAdmissions = relowering._reliedLetLiterals.Count > 0 || relowering._reliedOnDeclinedClosureType || DeclinedRetryWithoutLetsEnabled;
        bool agreesWithLets = relowering._diag.StructuredErrors.Count == 0
            && (relowering._closureDataAdmittedTypes.Count > 0 || reliedBesideAdmissions)
            && relowering.AgreesWithLetLiteralCaptures();
        if (agreesWithLets && relowering.FinishedClosureTypesAgree(facts) && relowering.AgreesWithClosureDataAdmissions(second))
        {
            return (relowering, second);
        }

        if (relowering._finishedClosureTypesDisagreed)
        {
            // Lowered once more without the answers that did not hold; it asks for no such check.
            _unifiesOpenClosureTypes = false;
            return Relower(program, facts, soundLetLiterals, createRelowering);
        }

        _onlyAdmissionsDisagreed = agreesWithLets && (reliedBesideAdmissions || relowering.CopiedOpenCaptures());
        return null;
    }

    // The last rejected lowering relied on let literals or on a declined type, and was rejected for
    // its admissions alone.
    private bool _onlyAdmissionsDisagreed;

    // A lowering with every function type declined knows which are, where the first lowering does not
    // yet: a list literal keeps the closures calls returned to it, and a function hands on what its
    // arena closure reads. It is tried behind rejected admissions whether or not a let was relied on,
    // and kept when it changes the program's own functions (GRC_NO_DECLINEDRETRYWITHOUTLETS).
    private static bool DeclinedRetryWithoutLetsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DECLINEDRETRYWITHOUTLETS") is null;

    // The labels whose copier copies a captured closure of an open type (ClassifyClosureNormalizerCapture).
    private readonly HashSet<string> _openCaptureCopierLabels = new(StringComparer.Ordinal);

    // A lowering whose labels agree with its admissions only by such copiers gives every closure of
    // the program an environment copier and a dropper. In a program that keeps its closures in the
    // arena (a parser's curried functions) nothing ever runs them, and they were a tenth of its
    // code. The lowering is kept when it changes the program's own functions; otherwise, and in a
    // program over the let literals' lowering budget, it is rejected as it was without the copiers.
    private bool GainsNothingFromOpenCaptureCopiers(IrProgram first, (Lowering Lowering, IrProgram Program) accepted)
    {
        Lowering relowering = accepted.Lowering;
        if (relowering._openCaptureCopierLabels.Count == 0
            || relowering.AgreesWithClosureDataAdmissions(accepted.Program, relowering._openCaptureCopierLabels)
            || (FitsLetLiteralFixpointBudget(first) && !HaveSameOwnInstructions(first, accepted.Program)))
        {
            return false;
        }

        _onlyAdmissionsDisagreed = relowering._reliedLetLiterals.Count > 0 || relowering._reliedOnDeclinedClosureType || relowering.CopiedOpenCaptures();
        return true;
    }

    // Whether the program's own functions hold as many instructions of each kind, on the counted
    // heap and off it. A lowering that gives a value an owner retains, copies, releases or reports it
    // there; the slots it empties and never fills are no difference.
    private static bool HaveSameOwnInstructions(IrProgram left, IrProgram right)
    {
        Dictionary<(Type Kind, bool Counted), int> counts = [];
        foreach (IrInst instruction in OwnInstructions(left))
        {
            counts[InstructionKind(instruction)] = counts.GetValueOrDefault(InstructionKind(instruction)) + 1;
        }

        foreach (IrInst instruction in OwnInstructions(right))
        {
            counts[InstructionKind(instruction)] = counts.GetValueOrDefault(InstructionKind(instruction)) - 1;
        }

        if (Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null)
        {
            Console.Error.WriteLine($"closure-data own instructions changed: {string.Join(" ", counts.Where(entry => entry.Value != 0).Select(entry => $"{entry.Key.Kind.Name}{(entry.Key.Counted ? "+" : "")}:{-entry.Value}"))}");
        }

        return counts.Values.All(count => count == 0);
    }

    private static (Type Kind, bool Counted) InstructionKind(IrInst instruction)
        => (instruction.GetType(), instruction switch
        {
            IrInst.MakeClosure { RuntimeManaged: true } or IrInst.Alloc { RuntimeManaged: true } or IrInst.AllocAdt { RuntimeManaged: true }
                or IrInst.RcDup { RuntimeManaged: true } or IrInst.RcDrop { RuntimeManaged: true } or IrInst.ConcatStr { RuntimeManaged: true }
                or IrInst.CopyOutClosure { RuntimeManaged: true } or IrInst.CopyOutList { RuntimeManaged: true } or IrInst.CopyOutArena { RuntimeManaged: true } => true,
            _ => false,
        });

    private static IEnumerable<IrInst> OwnInstructions(IrProgram program)
        => FunctionsThatCanRun(program)
            .Where(IsOwnFunction)
            .SelectMany(function => function.Instructions)
            .Where(instruction => instruction is not (IrInst.LoadConstInt or IrInst.StoreLocal));

    private static bool IsOwnFunction(IrFunction function)
        => !function.Label.StartsWith("__", StringComparison.Ordinal)
            && !function.Label.EndsWith("$env_normalize", StringComparison.Ordinal);

    // A lowering relying on the admissions can make a counted closure the first one did not, of a
    // type variables of which could stand for an admitted type (a constrained function's stage
    // retaining a top-level list, `a -> a`, beside an admitted `List(Str) -> List(Str)`). It was
    // then given up with the let literals it relied on as well, which no such closure makes
    // unsound. The program is lowered once more with those lets and every function type declined, as
    // in the first lowering: a list of closures over them gets its owner, and no closure gets the
    // environment copier and dropper an admission asks for. A program over the let literals'
    // lowering budget keeps the first lowering (GRC_NO_CLOSUREDATARETRY).
    private (Lowering? Lowering, IrProgram Program)? RelowerWithLetLiteralsAlone(
        Program program,
        IrProgram first,
        List<ClosureLabelFact> facts,
        HashSet<LetLiteralKey> soundLetLiterals,
        Func<Lowering> createRelowering)
    {
        if (!_onlyAdmissionsDisagreed
            || Environment.GetEnvironmentVariable("GRC_NO_CLOSUREDATARETRY") is not null
            || !FitsLetLiteralFixpointBudget(first))
        {
            return null;
        }

        // A label of no known type that lacks the bit may be a closure of any type.
        facts.Add(new ClosureLabelFact("every closure type", Type: null, CoveredIf: null));
        return Relower(program, facts, soundLetLiterals, createRelowering) is { } accepted
            && OwnInstructionCount(accepted.Program) != OwnInstructionCount(first)
                ? accepted
                : null;
    }

    // The instructions of the program's own functions, without the copiers and droppers of closure
    // environments and values. An owner a lowering gives a value is stored and released there, so
    // a lowering that leaves this count as it was only made copiers larger.
    private static int OwnInstructionCount(IrProgram program)
        => program.EntryFunction.Instructions.Count
            + program.Functions.Where(IsOwnFunction).Sum(function => function.Instructions.Count);

    // A label this lowering made without the bit, of a type it admitted, would put an arena pointer
    // into reference-counted data. The labels named are judged as lacking it.
    private bool AgreesWithClosureDataAdmissions(IrProgram program, HashSet<string>? withoutBit = null, bool closedTypesOnly = false)
    {
        List<TypeRef> admitted = closedTypesOnly ? _closureDataAdmittedTypes.FindAll(type => !ValueTypeRemainsAbstract(type)) : _closureDataAdmittedTypes;
        foreach (ClosureLabelFact fact in CollectClosureLabelFacts(program, label => program.EnvironmentOwnedWhenCopiedLabels.Contains(label) && withoutBit?.Contains(label) != true))
        {
            if (fact.CoveredIf is not null)
            {
                continue;
            }

            foreach (TypeRef type in admitted)
            {
                if (fact.Type is null || ClosureTypesMayMeet(fact.Type, type))
                {
                    if (Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null)
                    {
                        Console.Error.WriteLine($"closure-data disagreement: {fact.Label} {(fact.Type is null ? "?" : Pretty(fact.Type))} vs admitted {Pretty(type)}");
                    }

                    return false;
                }
            }
        }

        return true;
    }

    // Whether a closure label's type, its unresolved variables standing for any type, can be the
    // resolved type.
    private static bool ClosureTypeMayBe(TypeRef labelType, TypeRef type)
    {
        return (labelType, type) switch
        {
            (TypeRef.TVar or TypeRef.TTypeParam, _) or (_, TypeRef.TVar or TypeRef.TTypeParam) => true,
            (TypeRef.TFun left, TypeRef.TFun right) => ClosureTypeMayBe(left.Arg, right.Arg) && ClosureTypeMayBe(left.Ret, right.Ret),
            (TypeRef.TList left, TypeRef.TList right) => ClosureTypeMayBe(left.Element, right.Element),
            (TypeRef.TTuple left, TypeRef.TTuple right) => left.Elements.Count == right.Elements.Count
                && left.Elements.Zip(right.Elements).All(pair => ClosureTypeMayBe(pair.First, pair.Second)),
            (TypeRef.TNamedType left, TypeRef.TNamedType right) => string.Equals(left.Symbol.Name, right.Symbol.Name, StringComparison.Ordinal)
                && left.TypeArgs.Count == right.TypeArgs.Count
                && left.TypeArgs.Zip(right.TypeArgs).All(pair => ClosureTypeMayBe(pair.First, pair.Second)),
            (TypeRef.TUInt left, TypeRef.TUInt right) => left.Bits == right.Bits,
            _ => labelType.GetType() == type.GetType(),
        };
    }

    private TypeRef ResolveTypeDeep(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        return pruned switch
        {
            TypeRef.TFun fun => fun with { Arg = ResolveTypeDeep(fun.Arg), Ret = ResolveTypeDeep(fun.Ret) },
            TypeRef.TList list => new TypeRef.TList(ResolveTypeDeep(list.Element)),
            TypeRef.TTuple tuple => new TypeRef.TTuple([.. tuple.Elements.Select(ResolveTypeDeep)]),
            TypeRef.TNamedType named => new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(ResolveTypeDeep)]),
            _ => pruned,
        };
    }
}
