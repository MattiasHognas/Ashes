using Ashes.Frontend;

namespace Ashes.Semantics;

// A successor that is the closure a known callee builds around the closure it is given
// (`lambda |> wrap |> loop(i - 1)`) is the callee's arena closure, borrowing the literal and,
// through it, the iteration's let owners: the loop parameter kept the arena placement and those
// owners were never released. The call result is copied onto the reference-counted heap by its
// label's normalizer, so the successor holds references of its own to everything it reaches and the
// position counts its call results; the arena original dies with the iteration
// (GRC_NO_SUCCESSORSTAGECLOSURECOPY).
public sealed partial class Lowering
{
    // The arguments of the calls whose result was copied for a successor: nothing but the copy reads
    // the call's arena result.
    private readonly HashSet<(List<IrInst> Body, int ArgumentTemp)> _successorCopiedStageCallArguments = [];

    // Calls whose stage closure's label captures closures (the callee's closure parameter): its
    // normalizer copies them only once their function types are admitted to reference-counted data,
    // which a first lowering never does. By the call's result definition, the captured types.
    private readonly Dictionary<IrInst, List<TypeRef>> _stageClosureResultsAwaitingAdmission = new(ReferenceEqualityComparer.Instance);

    private static bool SuccessorStageClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORSTAGECLOSURECOPY") is null;

    private static bool SuccessorStageClosureAdmissionEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORSTAGECLOSUREADMISSION") is null;

    private void NoteStageClosureResultAwaitingAdmission(IrInst definition, string label)
    {
        if (_closureLabelCoverage.TryGetValue(label, out List<TypeRef>? dependencies)
            && dependencies is { Count: > 0 }
            && dependencies.All(dependency => Prune(dependency) is TypeRef.TFun))
        {
            _stageClosureResultsAwaitingAdmission[definition] = dependencies;
        }
    }

    // A successor built by such a call asks the closure gate about the captured closures' types:
    // when they are admitted, the program is lowered again, the label gets its normalizer, and the
    // successor is copied as above.
    private void AskAdmissionForSuccessorStageClosure(IrInst definition)
    {
        if (!SuccessorStageClosureAdmissionEnabled
            || !_stageClosureResultsAwaitingAdmission.TryGetValue(definition, out List<TypeRef>? dependencies))
        {
            return;
        }

        foreach (TypeRef dependency in dependencies)
        {
            _ = IsClosureDataAdmissible(dependency);
        }
    }

    private int CountSuccessorStageClosureResult(Expr argument, int temp, TypeRef type)
    {
        if (CountsLetBoundSuccessorStageClosure(argument, temp, type))
        {
            return EmitStageClosureResultCopy(temp, Prune(type));
        }

        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || !SuccessorStageClosureCopyEnabled
            || argument is not Expr.Call
            || Prune(type) is not TypeRef.TFun function
            || IsRuntimeManagedResultTemp(temp)
            || DefinitionOf(temp) is not { } definition)
        {
            return temp;
        }

        if (!_normalizableStageClosureResults.Contains(definition))
        {
            AskAdmissionForSuccessorStageClosure(definition);
            return temp;
        }

        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.CallKnown known when known.Target == temp:
                    _successorCopiedStageCallArguments.Add((_inst, known.ArgTemp));
                    break;
                case IrInst.CallClosure call when call.Target == temp:
                    _successorCopiedStageCallArguments.Add((_inst, call.ArgTemp));
                    break;
            }
        }

        return EmitStageClosureResultCopy(temp, function);
    }

    // The same closure named by a `let` of the iteration (`let f = emitAdd("p")(r) in go(n - 1)(f)`):
    // the arena closure reads the iteration's owners the back edge releases, so the successor is
    // the closure's counted copy, holding references of its own. The let may read the arena
    // original elsewhere in the iteration, so the call's argument is not recorded as read by the copy
    // alone (GRC_NO_LETSUCCESSORSTAGECLOSURECOPY).
    private bool CountsLetBoundSuccessorStageClosure(Expr argument, int temp, TypeRef type)
        => GeneralRcEnabled
            && StageClosureResultOwnsRuleEnabled
            && SuccessorStageClosureCopyEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_LETSUCCESSORSTAGECLOSURECOPY") is null
            && argument is Expr.Var { Name: var name }
            && (_tcoCtx is not { } tco || !tco.ParamNames.Contains(name, StringComparer.Ordinal))
            && Prune(type) is TypeRef.TFun
            && !IsRuntimeManagedResultTemp(temp)
            && IsNormalizableStageClosureValue(temp, Prune(type))
            && (!LetSuccessorNeedsStageClosureEnabled
                || ReachesStageClosureResult(temp, 0, TupleElementLetSuccessorCopyEnabled));

    // A successor read out of a tuple by a pattern (`let p = (probe, i) in match p with | (h, n) ->
    // drive(..)(h)(i - 1)`) reaches the back edge through the tuple's element load, which the let-cell
    // successor rule does not follow, so the cell retains are not released behind the back edge's
    // copy; such a successor is copied here, as the tuple-pattern rule's counted position expects
    // (GRC_NO_TUPLEELEMENTLETSUCCESSORCOPY).
    private static bool TupleElementLetSuccessorCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLEELEMENTLETSUCCESSORCOPY") is null;

    // A let whose every source is a closure literal of the body (`let g = given (k) -> nameOf(context)
    // + ... in go(n - 1)(g)`) names no curry stage's closure: the back edge copies such a successor
    // itself, and the retains its captured arena cells hold are released behind that copy
    // (Lowering.LetBoundSuccessorCellClosure.cs). Copied here instead, the successor was the copy
    // and the cells' retains were never released, so the copy is made only when some source is a
    // stage's closure (GRC_NO_LETSUCCESSORNEEDSSTAGECLOSURE).
    private static bool LetSuccessorNeedsStageClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETSUCCESSORNEEDSSTAGECLOSURE") is null;

    // Whether a stage closure recorded by its call is among the values the temp may hold, through
    // the borrows, identity calls, tuple elements and slot stores IsNormalizableStageClosureValue
    // follows; with tupleElement, also whether the temp is read out of an arena tuple's element.
    private bool ReachesStageClosureResult(int temp, int depth, bool tupleElement)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is null || depth > 8)
        {
            return false;
        }

        if (_normalizableStageClosureResults.Contains(definition))
        {
            return true;
        }

        return definition switch
        {
            IrInst.Borrow borrow => ReachesStageClosureResult(borrow.SourceTemp, depth, tupleElement),
            _ when _identityCallsOfClosures.Contains(definition) => ReachesStageClosureResult(IdentityCallArgument(definition), depth, tupleElement),
            IrInst.LoadMemOffset field => ArenaTupleElementStore(field) is int source
                && (tupleElement || ReachesStageClosureResult(source, depth + 1, tupleElement)),
            IrInst.LoadLocal { Slot: int slot } => _inst.Any(instruction => instruction is IrInst.StoreLocal store
                && store.Slot == slot
                && ReachesStageClosureResult(store.Source, depth + 1, tupleElement)),
            _ => false,
        };
    }
}
