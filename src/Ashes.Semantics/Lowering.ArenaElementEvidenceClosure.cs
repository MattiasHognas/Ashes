namespace Ashes.Semantics;

// A constrained function read at its evidence as an element of an arena aggregate (`Some(pairUp)`,
// `[pairUp]` with `pairUp x = (x + x, tag)` over Add) is the closure its dictionary stage built, on
// the counted heap with references of its own to its captures. The arena constructor or cons cell
// that stores it releases nothing, and no owner kept it: the closure, its environment and the
// captured string leaked. Stored into an arena cell, the closure is replaced by its arena copy
// running the twin of its label (Lowering.ArenaClosureTwin.cs), made in the same arena window as the
// cell, and the counted closure is released. A label without a copy keeps the counted closure as
// before. The closure's label is lowered inside the dictionary-taking body, so it keeps that body's
// type variables and captures its dictionary's methods: its twin is lowered with the dictionary
// parameters that were active where the label was defined, a dispatcher of an instance of its type
// meets it, and a captured method closure of a type with those variables is copied through the
// dispatcher of that type, which meets every label of an instance of it (each dispatcher matches a
// closure by its code, so the type only narrows the candidates)
// (GRC_NO_ARENAELEMENTEVIDENCECLOSURECOPY).
public sealed partial class Lowering
{
    private static bool ArenaElementEvidenceClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENAELEMENTEVIDENCECLOSURECOPY") is null;

    // The temps an element evidence read applied to its evidence, with the closure type they hold.
    // Taken by the arena cell right after the element is lowered; cleared there.
    private readonly Dictionary<int, TypeRef> _elementEvidenceClosureResults = [];

    private bool _elementEvidenceArenaCell;

    private void NoteElementEvidenceClosureResult(int appliedTemp, TypeRef resultType)
    {
        if (_elementEvidenceArenaCell
            && ArenaElementEvidenceClosureCopyEnabled
            && ArenaClosureTwinEnabled
            && GeneralRcEnabled
            && !_collectInferredTraitElaboration
            && Prune(resultType) is TypeRef.TFun function)
        {
            if (!HasFreeTypeVariables(function) && !ContainsUnresolvedLayoutType(function, []))
            {
                _elementEvidenceClosureResults[appliedTemp] = function;
            }
            else if (ArenaElementGenericEvidenceClosureCopyEnabled && ResolveTypeDeep(function) is TypeRef.TFun resolved)
            {
                _evidenceCaptureDispatcherTypes.Add(Pretty(resolved));
                _elementEvidenceClosureResults[appliedTemp] = resolved;
            }
        }
    }

    // Inside a constrained body the element's closure type keeps the body's type variables
    // (`Some(pairUp)` in `make`, itself over Add): the closure is copied through the dispatcher of
    // that type, which meets every label of an instance of it, as a constrained value's thunk
    // element is (GRC_NO_ARENAELEMENTGENERICEVIDENCECLOSURECOPY).
    private static bool ArenaElementGenericEvidenceClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENAELEMENTGENERICEVIDENCECLOSURECOPY") is null;

    // The applied closure an element temp holds: itself, or the closure it borrows.
    private int AppliedElementTemp(int elementTemp)
        => DefinitionOf(elementTemp) is IrInst.Borrow borrow && _elementEvidenceClosureResults.ContainsKey(borrow.SourceTemp)
            ? borrow.SourceTemp
            : elementTemp;

    // The value an arena cell stores for an element: the arena copy of the closure an element
    // evidence read applied, the counted original released; the element itself otherwise.
    private int CopyElementEvidenceClosureIntoArena(int elementTemp)
    {
        bool applied = _elementEvidenceClosureResults.Remove(AppliedElementTemp(elementTemp), out TypeRef? type);
        _elementEvidenceClosureResults.Clear();
        if (!applied)
        {
            return elementTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, elementTemp));
        string doneLabel = NewLabel("arena_element_evidence_closure_kept");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, elementTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, elementTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(type!), zeroTemp, elementTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, doneLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.RcDrop(elementTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // An arena constructor's field: the copy is the value the constructor stores.
    private LoweredValue ArenaFieldElementReadingEvidence(Ashes.Frontend.Expr argument, Func<LoweredValue> lowerField)
    {
        LoweredValue field = LowerElementReadingEvidence(argument, lowerField, arenaCell: true);
        int stored = CopyElementEvidenceClosureIntoArena(field.Temp);
        return stored == field.Temp ? field : CreateLoweredValue(stored, field.Type);
    }

    // A closure label lowered inside a dictionary-taking body captures that body's evidence and keeps
    // the body's type variables; its twin is lowered at the same type, its captures in the same
    // environment layout, and a dispatcher of an instance of that type meets it (its code decides).
    private bool IsEvidenceBodyTwinLabel(string closureLabel)
        => ArenaElementEvidenceClosureCopyEnabled
            && _closureLayoutsByLabel.TryGetValue(closureLabel, out (IReadOnlyList<string> Captures, int Records) layout)
            && layout.Captures.Any(capture => capture.StartsWith("__trait_", StringComparison.Ordinal));

    // The dictionary parameters active where an evidence body label was defined, by label: its twin
    // resolves its trait requirements through them, as its label did.
    private readonly Dictionary<string, Dictionary<string, List<ActiveTraitDictionaryParameter>>> _evidenceBodyTwinDictionaries = new(StringComparer.Ordinal);

    private void RecordEvidenceBodyTwinDictionaries(string label, IReadOnlyList<string> captures)
    {
        if (ArenaElementEvidenceClosureCopyEnabled
            && _activeTraitDictionaryParameters.Count > 0
            && captures.Any(capture => capture.StartsWith("__trait_", StringComparison.Ordinal)))
        {
            _evidenceBodyTwinDictionaries[label] = _activeTraitDictionaryParameters.ToDictionary(
                entry => entry.Key,
                entry => new List<ActiveTraitDictionaryParameter>(entry.Value),
                StringComparer.Ordinal);
        }
    }

    private Dictionary<string, List<ActiveTraitDictionaryParameter>>? EnterEvidenceBodyTwinDictionaries(string closureLabel)
    {
        if (!_evidenceBodyTwinDictionaries.TryGetValue(closureLabel, out Dictionary<string, List<ActiveTraitDictionaryParameter>>? recorded))
        {
            return null;
        }

        Dictionary<string, List<ActiveTraitDictionaryParameter>> saved = new(_activeTraitDictionaryParameters, StringComparer.Ordinal);
        ReplaceActiveTraitDictionaryParameters(recorded);
        return saved;
    }

    private void LeaveEvidenceBodyTwinDictionaries(Dictionary<string, List<ActiveTraitDictionaryParameter>>? saved)
    {
        if (saved is not null)
        {
            ReplaceActiveTraitDictionaryParameters(saved);
        }
    }

    private void ReplaceActiveTraitDictionaryParameters(Dictionary<string, List<ActiveTraitDictionaryParameter>> parameters)
    {
        _activeTraitDictionaryParameters.Clear();
        foreach ((string trait, List<ActiveTraitDictionaryParameter> list) in parameters)
        {
            _activeTraitDictionaryParameters[trait] = new List<ActiveTraitDictionaryParameter>(list);
        }
    }

    // While an evidence body label's environment copier is made: a captured closure of a type with
    // the body's variables (a dictionary's method, `a -> a -> a`) is copied through the dispatcher
    // of that type, which meets every label of an instance of it; the code decides which one.
    private bool _evidenceBodyCopierActive;

    // The types whose dispatchers an evidence body copier asked for.
    private readonly HashSet<string> _evidenceCaptureDispatcherTypes = new(StringComparer.Ordinal);

    private void SynthesizeEvidenceAwareEnvironmentCopier(string closureLabel, string label, string twin, List<TypeRef> plan)
    {
        bool saved = _evidenceBodyCopierActive;
        _evidenceBodyCopierActive = IsEvidenceBodyTwinLabel(closureLabel) || IsDictionaryEntryTwinLabel(closureLabel);
        try
        {
            if (_evidenceBodyCopierActive)
            {
                foreach (TypeRef type in plan.Where(type => type is TypeRef.TFun && HasFreeTypeVariables(type)))
                {
                    _evidenceCaptureDispatcherTypes.Add(Pretty(ResolveTypeDeep(type)));
                }
            }

            SynthesizeArenaEnvironmentCopier(label, twin, plan);
        }
        finally
        {
            _evidenceBodyCopierActive = saved;
        }
    }

    private bool EvidenceCaptureTypeAnswersLabel(TypeRef dispatcherType, TypeRef labelType)
        => _evidenceCaptureDispatcherTypes.Contains(Pretty(dispatcherType))
            && TypeInstanceMatches(dispatcherType, ResolveTypeDeep(labelType), []);

    private bool EvidenceBodyLabelAnswersType(string closureLabel, TypeRef labelType, TypeRef type)
        => IsEvidenceBodyTwinLabel(closureLabel)
            && TypeInstanceMatches(ResolveTypeDeep(labelType), type, []);

    // Whether a type with variables has the concrete type as an instance, each variable standing for
    // one type throughout.
    private bool TypeInstanceMatches(TypeRef general, TypeRef concrete, Dictionary<int, TypeRef> bound)
    {
        general = Prune(general);
        concrete = Prune(concrete);
        if (general is TypeRef.TVar variable)
        {
            if (bound.TryGetValue(variable.Id, out TypeRef? earlier))
            {
                return TypesStructurallyEqual(earlier, concrete);
            }

            bound[variable.Id] = concrete;
            return true;
        }

        return (general, concrete) switch
        {
            (TypeRef.TFun generalFunction, TypeRef.TFun concreteFunction)
                => TypeInstanceMatches(generalFunction.Arg, concreteFunction.Arg, bound) && TypeInstanceMatches(generalFunction.Ret, concreteFunction.Ret, bound),
            (TypeRef.TList generalList, TypeRef.TList concreteList) => TypeInstanceMatches(generalList.Element, concreteList.Element, bound),
            (TypeRef.TTuple generalTuple, TypeRef.TTuple concreteTuple) => generalTuple.Elements.Count == concreteTuple.Elements.Count
                && generalTuple.Elements.Zip(concreteTuple.Elements).All(pair => TypeInstanceMatches(pair.First, pair.Second, bound)),
            (TypeRef.TNamedType generalNamed, TypeRef.TNamedType concreteNamed)
                => string.Equals(generalNamed.Symbol.Name, concreteNamed.Symbol.Name, StringComparison.Ordinal)
                    && generalNamed.TypeArgs.Count == concreteNamed.TypeArgs.Count
                    && generalNamed.TypeArgs.Zip(concreteNamed.TypeArgs).All(pair => TypeInstanceMatches(pair.First, pair.Second, bound)),
            _ => TypesStructurallyEqual(general, concrete),
        };
    }

    // A constrained aggregate value's thunk element (`p = (pairUp, 1)` inside a constrained body): a
    // caller that asked for the parts takes the counted closure over; one that did not reads the
    // arena tuple as borrowed, so nothing released the closure. Unasked, the element is the arena
    // copy, the counted closure released; the tuple's lowering does it once it knows the tuple is
    // an arena one.
    private readonly Dictionary<int, TypeRef> _unaskedEvidenceThunkElements = [];

    private void NoteEvidenceThunkElement(int resultTemp, TypeRef resultType)
    {
        if (_elementEvidenceArenaCell
            && ArenaElementEvidenceClosureCopyEnabled
            && ArenaClosureTwinEnabled
            && GeneralRcEnabled
            && !_collectInferredTraitElaboration
            && Prune(resultType) is TypeRef.TFun function)
        {
            TypeRef resolved = ResolveTypeDeep(function);
            if (HasFreeTypeVariables(resolved))
            {
                _evidenceCaptureDispatcherTypes.Add(Pretty(resolved));
            }

            _unaskedEvidenceThunkElements[resultTemp] = resolved;
        }
    }

    private int CopyUnaskedEvidenceThunkElementIntoArena(int resultTemp, TypeRef resolved)
    {

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string askedLabel = NewLabel("evidence_thunk_element_asked");
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, TupleResultPartsRequestBit));
        int andTemp = NewTemp();
        Emit(new IrInst.AndInt(andTemp, wordTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int unaskedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(unaskedTemp, andTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(unaskedTemp, askedLabel));
        _elementEvidenceClosureResults.Clear();
        _elementEvidenceClosureResults[resultTemp] = resolved;
        Emit(new IrInst.StoreLocal(resultSlot, CopyElementEvidenceClosureIntoArena(resultTemp)));
        Emit(new IrInst.Label(askedLabel));
        int loadedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(loadedTemp, resultSlot));
        return loadedTemp;
    }

    // The owned slots keeping the counted closure a constrained function's value read applied (`let
    // p = pairUp` inside a constrained body). Its type keeps the body's variables; stored into a
    // returned arena literal (`(p, x + x)`), the slot was never released. The returned aggregate's
    // closure field demote takes such a slot too: its copy runs the twin of an evidence body label,
    // through a dispatcher meeting the labels of an instance of the slot's type
    // (GRC_NO_EVIDENCERESULTSLOTDEMOTE). Slots are numbered per function: they are kept by the
    // instruction list of the function they are emitted into, as the owned slots are.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _evidenceResultClosureSlotsByBody = new(ReferenceEqualityComparer.Instance);

    private HashSet<int> _evidenceResultClosureSlots
    {
        get
        {
            if (!_evidenceResultClosureSlotsByBody.TryGetValue(_inst, out HashSet<int>? slots))
            {
                slots = [];
                _evidenceResultClosureSlotsByBody[_inst] = slots;
            }

            return slots;
        }
    }

    private bool IsDemotableEvidenceResultSlot(int slot, TypeRef.TFun function)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_EVIDENCERESULTSLOTDEMOTE") is not null
            || !ArenaElementEvidenceClosureCopyEnabled
            || !_evidenceResultClosureSlots.Contains(slot))
        {
            return false;
        }

        _evidenceCaptureDispatcherTypes.Add(Pretty(ResolveTypeDeep(function)));
        return true;
    }

    // With only evidence result slots to demote, a field whose value is made from constants, the
    // function's parameter and its environment alone (`x + x` through the dictionary) cannot hold
    // one of those closures, built in this body: it is no reason to keep the slots. Returns the
    // number of fields left.
    private int DropEvidenceSlotIndependentFields(List<ArenaLiteralField> fields, List<GeneralRcOwnedSlot> closureSlots)
    {
        if (fields.Count > 0 && closureSlots.TrueForAll(owned => _evidenceResultClosureSlots.Contains(owned.Slot)))
        {
            fields.RemoveAll(field => ArenaLiteralFieldSource(field) is int source && IsMadeWithoutLocalSlots(source, 0));
            if (fields.Count == 0)
            {
                return 0;
            }
        }

        return fields.Count;
    }

    private int? ArenaLiteralFieldSource(ArenaLiteralField field)
    {
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.SetAdtField set when field.Adt && set.Ptr == field.BaseTemp && set.FieldIndex == field.Index:
                    return set.Source;
                case IrInst.StoreMemOffset memory when !field.Adt && memory.BasePtr == field.BaseTemp && memory.OffsetBytes == field.Index:
                    return memory.Source;
            }
        }

        return null;
    }

    // A value made by calls of the environment's closures on the parameter and constants.
    private bool IsMadeWithoutLocalSlots(int temp, int depth)
        => depth <= 16 && DefinitionOf(temp) switch
        {
            IrInst.LoadConstInt or IrInst.LoadConstStr or IrInst.LoadConstFloat or IrInst.LoadEnv => true,
            IrInst.LoadLocal { Slot: 1 } => true,
            IrInst.CallClosure call => IsMadeWithoutLocalSlots(call.ClosureTemp, depth + 1) && IsMadeWithoutLocalSlots(call.ArgTemp, depth + 1),
            _ => false,
        };

    // The tuple's elements that are closures an evidence read applied. Such a closure is not the
    // constrained function it was read from (`top` in `(top, clear)`, a counted value of an outer
    // let): the tuple holds the closure's own reference or its arena copy, so it takes no
    // reference on behalf of the function's owner (GRC_NO_APPLIEDEVIDENCEELEMENTRETAIN).
    private bool[] AppliedEvidenceElements(List<LoweredValue> elements)
        => [.. elements.Select(element => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDEVIDENCEELEMENTRETAIN") is null
            && (IsAppliedEvidenceTemp(element.Temp)
                || (DefinitionOf(element.Temp) is IrInst.Borrow borrow && IsAppliedEvidenceTemp(borrow.SourceTemp))))];

    // Whether the tuple is a constrained value's literal with such an element: taken for a counted
    // tuple because the function was a counted value (`(top, top)`), it was one its caller, reading
    // an arena tuple and its parts, never released (GRC_NO_ARENAEVIDENCETHUNKTUPLE).
    private bool HoldsEvidenceThunkElement(List<LoweredValue> elements)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENAEVIDENCETHUNKTUPLE") is null
            && _unaskedEvidenceThunkElements.Count > 0
            && elements.Exists(element => _unaskedEvidenceThunkElements.ContainsKey(
                DefinitionOf(element.Temp) is IrInst.Borrow borrow ? borrow.SourceTemp : element.Temp));

    private bool IsAppliedEvidenceTemp(int temp)
        => _elementEvidenceClosureResults.ContainsKey(temp) || _unaskedEvidenceThunkElements.ContainsKey(temp);

    // An arena tuple's elements, right before the tuple is allocated: each closure an element
    // evidence read applied is replaced by its arena copy. A counted tuple owns them as they are.
    private void CopyElementEvidenceClosuresIntoArenaTuple(List<LoweredValue> elements, bool runtimeManaged)
    {
        Dictionary<int, TypeRef> applied = new(_elementEvidenceClosureResults);
        Dictionary<int, TypeRef> thunkElements = new(_unaskedEvidenceThunkElements);
        _elementEvidenceClosureResults.Clear();
        _unaskedEvidenceThunkElements.Clear();
        if (runtimeManaged)
        {
            return;
        }

        for (int index = 0; index < elements.Count; index++)
        {
            int elementTemp = elements[index].Temp;
            int thunkTemp = DefinitionOf(elementTemp) is IrInst.Borrow thunkBorrow ? thunkBorrow.SourceTemp : elementTemp;
            if (thunkElements.TryGetValue(thunkTemp, out TypeRef? thunkType))
            {
                elements[index] = CreateLoweredValue(CopyUnaskedEvidenceThunkElementIntoArena(elementTemp, thunkType), elements[index].Type);
                continue;
            }

            int appliedTemp = DefinitionOf(elementTemp) is IrInst.Borrow borrow && applied.ContainsKey(borrow.SourceTemp)
                ? borrow.SourceTemp
                : elementTemp;
            if (applied.Remove(appliedTemp, out TypeRef? type))
            {
                _elementEvidenceClosureResults[appliedTemp] = type;
                elements[index] = CreateLoweredValue(CopyElementEvidenceClosureIntoArena(elementTemp), elements[index].Type);
            }
        }
    }

    // A list literal's arena cell already stores the head: the copy is written over it.
    private bool CopyArenaCellEvidenceClosureHead(int cellTemp, int headTemp, bool cellCounted)
    {
        if (cellCounted || !_elementEvidenceClosureResults.ContainsKey(AppliedElementTemp(headTemp)))
        {
            _elementEvidenceClosureResults.Clear();
            return false;
        }

        int copyTemp = CopyElementEvidenceClosureIntoArena(headTemp);
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, copyTemp));
        return true;
    }
}
