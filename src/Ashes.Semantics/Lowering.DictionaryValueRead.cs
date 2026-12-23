using Ashes.Frontend;

namespace Ashes.Semantics;

// A let-bound value generalized over a trait (`let pair = (double, 1)` with `Add(a)`, a list of
// constrained functions) is compiled as a closure taking the dictionaries and returning the value.
// A call argument already applies that closure's evidence at the parameter's type; a plain read (a
// match scrutinee, a field read, an operand) took the closure itself for the value. Such a read now
// applies the evidence at the instantiated type, resolved statically: the constraint types this read
// takes are recorded by the discovery pass and pinned here, since what settles them (a use of the
// value's parts) is often lowered after the read (GRC_NO_DICTIONARYVALUEREAD).
public sealed partial class Lowering
{
    private const int DictionaryValueReadSiteCount = -3;

    private static bool DictionaryValueReadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYVALUEREAD") is null;

    // A constrained function read as a value (stored in a list, a record or a constructor, an arm of
    // a match or an `if`) is the dictionary-taking closure too; a call root, a call argument and a
    // closure capture apply or pass its evidence themselves, and every other read applies it here
    // as a value read does (GRC_NO_DICTIONARYFUNCTIONVALUEREAD).
    private static bool DictionaryFunctionValueReadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYFUNCTIONVALUEREAD") is null;

    // A constrained function read as a plain value at settled types (a list literal's element, an
    // `if` branch, beside a closure of a concrete type) is applied to its evidence there, as a call
    // argument's is: read raw, the dictionary-taking closure was later called with the first real
    // argument as its dictionary (GRC_NO_CONCRETEFUNCTIONVALUEREAD).
    private static bool ConcreteFunctionValueReadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONCRETEFUNCTIONVALUEREAD") is null;

    private (int Temp, TypeRef Type)? TryLowerDictionaryValueRead(string name, Expr reference, Binding binding, LoweredValueRequest request)
    {
        TypeScheme? scheme = binding switch
        {
            Binding.Scheme local => local.S,
            Binding.EnvScheme captured => captured.S,
            _ => null,
        };
        if (!DictionaryValueReadEnabled
            || _suppressActiveTraitDictionaryReferenceDepth > 0
            || scheme is null
            || scheme.Constraints.Count == 0
            || (Prune(scheme.Body) is TypeRef.TFun && !(DictionaryFunctionValueReadEnabled && ConcreteFunctionValueReadEnabled)))
        {
            return null;
        }

        // The discovery pass passes no dictionaries; it reads the value as before, at an
        // instantiation of its own whose settled types the emitting pass pins.
        TraitDictionaryFunctionInfo? info = null;
        if (!_collectInferredTraitElaboration
            && (!TryGetTraitDictionaryInfo(name, binding, out info) || scheme.Constraints.Count != info!.Dictionaries.Count))
        {
            return null;
        }

        InstantiatedTypeScheme instantiated = InstantiateScheme(scheme);
        UnifyExpectedType(instantiated.Body, request);
        PinDictionaryEvidenceTypes(reference, DictionaryValueReadSiteCount, instantiated.Constraints, instantiated.Body);
        bool resolves = instantiated.Constraints.All(EvidenceResolvesHere);
        if (!resolves && !_collectInferredTraitElaboration)
        {
            ReportUnsuppliedReadInTypeCopy(reference, instantiated.Constraints);
            return null;
        }

        RequireTraitConstraints(instantiated.Constraints);
        int functionTemp = NewTemp();
        Emit(binding is Binding.Scheme slot
            ? new IrInst.LoadLocal(functionTemp, slot.Slot)
            : new IrInst.LoadEnv(functionTemp, ((Binding.EnvScheme)binding).Index));
        if (!resolves || info is null)
        {
            // The discovery pass reads the value at this instantiation, so the uses that settle its
            // types settle the ones recorded for the read.
            return (functionTemp, instantiated.Body);
        }

        List<int> dictionaries = BuildResolvedTraitDictionaryArguments(name, info, instantiated.Constraints, GetSpan(reference));
        return ApplyDictionaryValueReadEvidence(functionTemp, dictionaries, Prune(instantiated.Body), reference, info);
    }

    private (int Temp, TypeRef Type) ApplyDictionaryValueReadEvidence(int functionTemp, List<int> dictionaries, TypeRef resultType, Expr reference, TraitDictionaryFunctionInfo info)
    {
        if (resultType is TypeRef.TFun)
        {
            return (ApplyStaticEvidenceValue(functionTemp, dictionaries, resultType, reference, info), resultType);
        }

        if (dictionaries.Count > 0 && EvidenceThunkLiteralParts(info, resultType) is { } thunk)
        {
            return (ApplyEvidenceAggregateThunk(functionTemp, dictionaries, resultType, thunk), resultType);
        }

        // The value is made afresh by each read, as a dictionary call's result is, and taken the same
        // way: kept in an owned slot released at the function's exit.
        bool requestsHandOver = dictionaries.Count > 0 && ThreadedEvidenceHandOverEnabled && RequestsStaticEvidenceResultHandOver(resultType);
        if (!requestsHandOver && AsksOwnersBehindReadValue(dictionaries, resultType))
        {
            return (ReadValueWithKeptOwners(functionTemp, dictionaries, resultType), resultType);
        }

        int applied = ApplyStaticEvidenceArgumentsInWindow(resultType, functionTemp, dictionaries, requestsHandOver, out int handOverMaskCellTemp, out DictionaryCallWindow window);
        return (FinishDictionaryCallResult(window, applied, resultType, handOverMaskCellTemp), resultType);
    }

    // A record generalized over a trait: its field is read from the value its evidence makes.
    private Binding AppliedDictionaryRecordReceiver(Expr.QualifiedVar fieldRead, Binding binding)
    {
        if (TryLowerDictionaryValueRead(fieldRead.Module, fieldRead, binding, default) is not { } applied)
        {
            return binding;
        }

        int appliedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(appliedSlot, applied.Temp));
        return new Binding.Local(appliedSlot, applied.Type);
    }

    // A goal this read can answer: every type it constrains is settled, or it is the requirement of
    // an enclosing dictionary-passing body, whose parameter supplies it.
    private bool EvidenceResolvesHere(TraitConstraint constraint)
        => FindActiveTraitDictionaryParameter(PruneTraitConstraint(constraint), exactOnly: true) is not null
            || !PruneTraitConstraint(constraint).TypeArgs.Any(ValueTypeRemainsAbstract);

    // The discovery pass records the constraint types at the read; the emitting pass takes the ones
    // its whole-program substitution settled.
    private void PinDictionaryEvidenceTypes(Expr reference, int siteCount, IReadOnlyList<TraitConstraint> constraints, TypeRef siteType)
    {
        if (CallResultTypeKey(reference, siteCount) is not { } key)
        {
            return;
        }

        List<TypeRef> types = [.. constraints.SelectMany(constraint => constraint.TypeArgs)];
        if (_collectInferredTraitElaboration)
        {
            _pendingConstrainedCallTypes.Add((key, types));
            _pendingEvidenceSiteTypes.Add((key, siteType));
        }
        else if (_provenConstrainedCallTypes.TryGetValue(key, out List<TypeRef>? proven) && proven.Count == types.Count)
        {
            List<TypeRef?>? aligned = AlignedDiscoveredEvidenceTypes(key, constraints, siteType);
            for (int index = 0; index < types.Count; index++)
            {
                PinSettledParts(types[index], aligned?[index] ?? proven[index]);
            }
        }
        else
        {
            PinSharedBodyEvidenceTypes(reference, siteCount, constraints, siteType);
            if (AlignedDiscoveredEvidenceTypes(key, constraints, siteType) is { } aligned)
            {
                PinDiscoveredEvidenceVariables(aligned, constraints);
            }
        }
    }

    // A dictionary function whose constrained type occurs only in its result (`pairOf u = (double, 1)`)
    // has that type settled by a use lowered after the call; the call pins the constraint types the
    // discovery pass settled, as a value read does (GRC_NO_DICTIONARYCALLTYPES).
    private const int DictionaryCallConstraintSiteCount = -4;

    private void PinDictionaryCallConstraintTypes(Expr rootExpression, IReadOnlyList<TraitConstraint> constraints, TypeRef calleeType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYCALLTYPES") is null)
        {
            PinDictionaryEvidenceTypes(rootExpression, DictionaryCallConstraintSiteCount, constraints, calleeType);
        }
    }

    // Discovery pass: the constraints each instantiated callee type carries, so a call to a function
    // that takes no dictionaries yet in this pass records them for the emitting pass.
    private readonly Dictionary<TypeRef, IReadOnlyList<TraitConstraint>> _instantiatedCallConstraints =
        new(ReferenceEqualityComparer.Instance);

    private void NoteInstantiatedCallConstraints(TypeRef type, IReadOnlyList<TraitConstraint> constraints)
    {
        if (_collectInferredTraitElaboration && constraints.Count != 0 && type is TypeRef.TFun)
        {
            _instantiatedCallConstraints[type] = constraints;
        }
    }

    private void RecordDictionaryCallConstraintTypes(Expr rootExpression, TypeRef calleeType)
    {
        if (_collectInferredTraitElaboration
            && _instantiatedCallConstraints.TryGetValue(Prune(calleeType), out IReadOnlyList<TraitConstraint>? constraints))
        {
            PinDictionaryCallConstraintTypes(rootExpression, constraints, calleeType);
        }
    }
}
