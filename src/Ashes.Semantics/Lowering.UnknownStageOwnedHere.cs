namespace Ashes.Semantics;

// A stage of an unknown closure whose caller offers no list of owners
// (Lowering.UnknownStageOwner.cs). It is asked for as an arena value, and a stage capturing more
// than flat values has no arena copy: it came back counted, held by nobody. `let through f i st =
// f(i)(st)` over a program function reading two lists of the program lost the stage `f(i)` and its
// references to both lists on every call. A function whose own result holds nothing of the stage, a
// scalar or a value with references of its own, can own the stage itself: it asks for the stage
// whole, keeps it in a slot and releases it as the last thing before it returns. Whether the result
// is such a one is known at the return only, so the request is a constant, off until then
// (GRC_NO_UNKNOWNSTAGEOWNEDHERE). A loop keeps what it has: its slot would hold the last round's
// stage alone.
public sealed partial class Lowering
{
    private static bool UnknownStageOwnedHereEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNSTAGEOWNEDHERE") is null;

    // `Push` is the store handing the stage to the caller's list, taken when the caller asked instead.
    private readonly record struct StageOwnedHere(int RequestTemp, int Slot, int StageTemp = -1, IrInst? Push = null);

    private static readonly TypeRef StageOwnedHereType = new TypeRef.TFun(new TypeRef.TInt(), new TypeRef.TInt());

    // The stages of the function whose body is being lowered, by that body.
    private readonly Dictionary<List<IrInst>, List<StageOwnedHere>> _stagesOwnedHere = new(ReferenceEqualityComparer.Instance);

    // The request for a stage this function may come to own, off for now; null where it never can.
    private StageOwnedHere? ReserveStageOwnedHere()
    {
        if (!UnknownStageOwnedHereEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is not null)
        {
            return null;
        }

        int requestTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestTemp, 0));
        return new StageOwnedHere(requestTemp, NewLocal());
    }

    private void NoteStageOwnedHere(StageOwnedHere? reserved, int stageTemp)
    {
        if (reserved is not { } stage)
        {
            return;
        }

        if (!_stagesOwnedHere.TryGetValue(_inst, out List<StageOwnedHere>? stages))
        {
            stages = [];
            _stagesOwnedHere[_inst] = stages;
        }

        stages.Add(stage with
        {
            StageTemp = stageTemp,
            Push = _inst.FindLast(instruction => instruction is IrInst.StoreMemOffset store && store.Source == stageTemp),
        });
    }

    // The stages this function applies and does nothing else with. Where the callee's stages are known
    // to be counted the call settles them itself, released or kept behind an arena result that reads
    // what they own (KeepOwningStagesBehindArenaResult): owned here as well, they were released twice.
    private List<StageOwnedHere> StagesOnlyApplied(List<StageOwnedHere> stages)
    {
        Dictionary<int, StageOwnedHere> byTemp = stages.ToDictionary(stage => stage.StageTemp);
        foreach (IrInst instruction in _inst)
        {
            foreach (int used in StateMachineTransform.GetUsedTemps(instruction))
            {
                if (byTemp.TryGetValue(used, out StageOwnedHere stage) && !OnlyApplies(instruction, stage))
                {
                    _ = byTemp.Remove(used);
                }
            }
        }

        return [.. byTemp.Values];
    }

    private static bool OnlyApplies(IrInst instruction, StageOwnedHere stage)
        => instruction switch
        {
            IrInst.CallClosure call => call.ClosureTemp == stage.StageTemp && call.ArgTemp != stage.StageTemp,
            IrInst.LoadMemOffset or IrInst.IsReferenceCounted or IrInst.CmpIntNe or IrInst.CmpIntEq => true,
            IrInst.StoreLocal store => store.Slot == stage.Slot,
            _ => ReferenceEquals(instruction, stage.Push),
        };

    // The function's result is settled and nothing more is read before the return. A result that
    // holds references of its own holds nothing of a stage; any other leaves the requests off.
    private void ReleaseStagesOwnedHere(int resultTemp, TypeRef resultType, bool resultIndependent, bool inLoop)
    {
        if (!_stagesOwnedHere.Remove(_inst, out List<StageOwnedHere>? stages)
            || inLoop
            || !(resultIndependent || CanArenaReset(resultType) || IsRuntimeManagedResultTemp(resultTemp)))
        {
            return;
        }

        stages = StagesOnlyApplied(stages);
        if (stages.Count == 0)
        {
            return;
        }

        HashSet<int> requests = [.. stages.Select(stage => stage.RequestTemp)];
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.LoadConstInt request && requests.Contains(request.Target))
            {
                _inst[index] = request with { Value = 1 };
            }
        }

        EmitGeneralRcOwnedSlotDrops([.. stages.Select(stage => new GeneralRcOwnedSlot(stage.Slot, StageOwnedHereType, Loop: null))]);
    }
}
