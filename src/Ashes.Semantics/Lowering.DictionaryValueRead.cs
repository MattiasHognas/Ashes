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
            || Prune(scheme.Body) is TypeRef.TFun)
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
        PinDictionaryValueReadTypes(reference, instantiated.Constraints);
        bool resolves = instantiated.Constraints.All(EvidenceResolvesHere);
        if (!resolves && !_collectInferredTraitElaboration)
        {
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
        TypeRef resultType = Prune(instantiated.Body);
        // The value is made afresh by each read, as a dictionary call's result is, and taken the same
        // way: kept in an owned slot released at the function's exit.
        bool requestsHandOver = dictionaries.Count > 0 && ThreadedEvidenceHandOverEnabled && RequestsStaticEvidenceResultHandOver(resultType);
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
    private void PinDictionaryValueReadTypes(Expr reference, IReadOnlyList<TraitConstraint> constraints)
    {
        if (CallResultTypeKey(reference, DictionaryValueReadSiteCount) is not { } key)
        {
            return;
        }

        List<TypeRef> types = [.. constraints.SelectMany(constraint => constraint.TypeArgs)];
        if (_collectInferredTraitElaboration)
        {
            _pendingConstrainedCallTypes.Add((key, types));
        }
        else if (_provenConstrainedCallTypes.TryGetValue(key, out List<TypeRef>? proven) && proven.Count == types.Count)
        {
            for (int index = 0; index < types.Count; index++)
            {
                PinSettledParts(types[index], proven[index]);
            }
        }
    }
}
