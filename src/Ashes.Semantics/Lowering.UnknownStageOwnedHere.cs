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

    private readonly record struct StageOwnedHere(int RequestTemp, int Slot);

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
        StageOwnedHere stage = new(requestTemp, NewLocal());
        if (!_stagesOwnedHere.TryGetValue(_inst, out List<StageOwnedHere>? stages))
        {
            stages = [];
            _stagesOwnedHere[_inst] = stages;
        }

        stages.Add(stage);
        return stage;
    }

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
