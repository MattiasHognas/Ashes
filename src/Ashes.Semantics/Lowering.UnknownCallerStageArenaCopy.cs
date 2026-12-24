using Ashes.Frontend;

namespace Ashes.Semantics;

// A generic function applying several arguments to a closure it cannot name (`let nameOf g =
// g(1)(2)`) does not know what its result holds: the final stage may return a view of the stage
// before it (a field read from its environment), so that stage cannot be released behind the
// result, and a stage a function returns as a counted closure of its own stayed live with its
// environment on every call. Such a caller asks for each stage before the last as an arena value,
// the request a string or a constructor result is asked for with; a function whose result is a
// counted closure it owns then returns the closure's arena copy, running the twin of its label
// (Lowering.ArenaClosureTwin.cs), and releases the counted one. The result may view the copy, which
// lives as any arena value of the call does. Only a closure whose captures are scalars, strings and
// constructors or tuples of those is copied: the copy's cost is then bounded by the captured cells,
// where a captured list or map would be copied whole on every call (GRC_NO_UNKNOWNCALLERSTAGECOPY).
// A task body reads the functions it calls out of its frame and can name none of them, so
// `mk(i)(Unit)` there is such a call (GRC_NO_TASKBODYARENASTAGE).
public sealed partial class Lowering
{
    private static bool UnknownCallerStageCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNCALLERSTAGECOPY") is null
            && ArenaClosureTwinEnabled;

    private bool RequestsArenaStageOfUnknownCallee(Expr rootExpr, int argumentCount, int index, TypeRef stageResultType)
        => UnknownCallerStageCopyEnabled
            && GeneralRcEnabled
            && !(_inCoroutineBody && Environment.GetEnvironmentVariable("GRC_NO_TASKBODYARENASTAGE") is not null)
            && index < argumentCount - 1
            && Prune(stageResultType) is TypeRef.TFun
            && CallRoot(rootExpr) is Expr.Var
            && !TryResolveKnownFunctionLabel(rootExpr, out _)
            && !AsksClosureVariableStage(rootExpr, argumentCount, index, stageResultType)
            && NoteUnknownStageApplied();

    // The function's result: its arena copy when the caller asked for one and the closure is one
    // the function made or copied for its caller.
    private int ReturnStageToUnknownCaller(int resultTemp, TypeRef resultType, bool inLoop)
    {
        if (!UnknownCallerStageCopyEnabled
            || !GeneralRcEnabled
            || inLoop
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || resultType is not TypeRef.TFun function
            || HasFreeTypeVariables(function)
            || ContainsUnresolvedLayoutType(function, [])
            || OwnedStageResultLabel(resultTemp, 0) is not { } label)
        {
            return resultTemp;
        }

        HandStageToUnknownCallerWhole(resultTemp);
        if (!CapturesOnlyFlatValues(label))
        {
            PushOwnedResultToUnknownCaller(resultTemp, resultType);
            return resultTemp;
        }

        NoteOpenStageTwinLabel(label);
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string keptLabel = NewLabel("unknown_caller_stage_kept");
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(wordTemp));
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, ArenaResultRequestBit | TupleResultPartsRequestBit));
        int requestTemp = NewTemp();
        Emit(new IrInst.AndInt(requestTemp, wordTemp, maskTemp));
        int arenaTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(arenaTemp, ArenaResultRequestBit));
        int askedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(askedTemp, requestTemp, arenaTemp));
        Emit(new IrInst.JumpIfFalse(askedTemp, keptLabel));
        EmitSkipUnlessReferenceCounted(resultTemp, keptLabel);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = EmitClosureDispatcherCopy(function, resultTemp, zeroTemp);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, keptLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.RcDrop(resultTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(keptLabel));
        int returnedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(returnedTemp, resultSlot));
        MarkRuntimeManagedTemp(returnedTemp, type: resultType);
        return returnedTemp;
    }

    // A stage of a polymorphic function (`pickR p r v = r`, `v` of any type) returned at a concrete
    // type: its label keeps the function's variables, and its captures, all of known flat types,
    // hold none of them, so its twin is lowered at that type and the dispatcher of the concrete
    // type meets it.
    private readonly HashSet<string> _openStageTwinLabels = new(StringComparer.Ordinal);

    private void NoteOpenStageTwinLabel(string label)
    {
        if (_closureLabelTypes.TryGetValue(label, out TypeRef? type) && HasFreeTypeVariables(ResolveTypeDeep(type)))
        {
            _openStageTwinLabels.Add(label);
        }
    }

    private bool OpenStageLabelAnswersType(string closureLabel, TypeRef labelType, TypeRef type)
        => _openStageTwinLabels.Contains(closureLabel)
            && TypeInstanceMatches(ResolveTypeDeep(labelType), type, []);

    private static bool OwnedStageOfEveryArmEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDSTAGEOFEVERYARM") is null;

    // The label of the closure when the function made it on the counted heap, or copied it there
    // from the arena closure a known stage call returned, for its own result.
    private string? OwnedStageResultLabel(int temp, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is IrInst.MakeClosure { RuntimeManaged: true } closure)
        {
            return closure.FuncLabel;
        }

        if (definition is IrInst.CopyOutClosure { RuntimeManaged: true } copy)
        {
            return DefinitionOf(copy.SrcTemp) is { } source ? _stageClosureResultLabels.GetValueOrDefault(source) : null;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot } || depth > 6)
        {
            return null;
        }

        // A slot a copy is stored into beside the arena closure it was made from: the copy names it. Any
        // other closure stored there, a join's arm that stays in the arena, is one the function does not
        // own: taking the result for counted because of the arms that are had the caller release it
        // both as a counted result and as one handed over (GRC_NO_OWNEDSTAGEOFEVERYARM).
        HashSet<string> labels = new(StringComparer.Ordinal);
        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        foreach (IrInst.StoreLocal store in stores)
        {
            if (OwnedStageResultLabel(store.Source, depth + 1) is { } label)
            {
                labels.Add(label);
            }
            else if (OwnedStageOfEveryArmEnabled
                && DefinitionOf(store.Source) is not IrInst.LoadConstInt { Value: 0 }
                && !stores.Exists(other => DefinitionOf(other.Source) is IrInst.CopyOutClosure copied && copied.SrcTemp == store.Source))
            {
                return null;
            }
        }

        return labels.Count == 1 ? labels.Single() : null;
    }

    // A captured closure counts when its code is known and its own captures are flat (a top-level
    // helper the stage's body calls).
    private bool CapturesOnlyFlatValues(string label, int depth = 0)
    {
        if (depth > 8 || !_closureLayoutsByLabel.TryGetValue(label, out (IReadOnlyList<string> Captures, int Records) layout) || layout.Records != 0)
        {
            return false;
        }

        if (layout.Captures.Count == 0)
        {
            return true;
        }

        if (ArenaEnvironmentCopyPlan(label) is not { } plan || !_arenaClosureTwinSources.TryGetValue(label, out ArenaClosureTwinSource? source))
        {
            return false;
        }

        for (int index = 0; index < plan.Count; index++)
        {
            bool flat = plan[index] is TypeRef.TFun
                ? source.KnownCaptureLabels.TryGetValue(layout.Captures[index], out string? captured) && CapturesOnlyFlatValues(captured, depth + 1)
                : IsFlatCapture(plan[index], new HashSet<string>(StringComparer.Ordinal));
            if (!flat)
            {
                return false;
            }
        }

        return true;
    }

    private bool IsFlatCapture(TypeRef type, HashSet<string> visiting)
    {
        TypeRef resolved = Prune(type);
        return resolved switch
        {
            _ when CanArenaReset(resolved) => true,
            TypeRef.TStr => true,
            TypeRef.TTuple tuple => tuple.Elements.All(element => IsFlatCapture(element, visiting)),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && visiting.Add(Pretty(named))
                && named.Symbol.Constructors.All(constructor => Enumerable.Range(0, constructor.Arity)
                    .All(field => IsFlatCapture(InstantiateConstructorParameterType(constructor, field, named), visiting)))
                && visiting.Remove(Pretty(named)),
            _ => false,
        };
    }
}
