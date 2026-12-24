using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena constructor cell handed to a call inside a loop's successor holds a reference to the loop
// parameter, or to the field of one, it is built around (`loop(i + 1)(cut(use(One(st))))`). The
// frame of the call releases such a reference only when the callee's result may keep the argument;
// for any other callee it was nobody's, and so it was for a trait's method and a constrained function
// (`loop(i + 1)(Adv.adv(Run(go = st.go))(st))`), whose calls open no frame. The reference goes to an
// owned slot, released at the back edge once the successors hold references of their own
// (GRC_NO_CALLCELLPARAMETERRETAIN).
public sealed partial class Lowering
{
    private bool InArgumentOfCallInsideLoop
        => _loweringCallArgumentInsideSuccessor || _constrainedCallArgument is not null;

    private bool KeepsCallCellParameterRetain(TypeRef type)
        => InArgumentOfCallInsideLoop
            && GeneralRcEnabled
            && !_inCoroutineBody
            && Environment.GetEnvironmentVariable("GRC_NO_CALLCELLPARAMETERRETAIN") is null
            && !CanArenaReset(Prune(type))
            && !ContainsUnresolvedLayoutType(Prune(type), [])
            && (Prune(type) is not TypeRef.TFun || OwnsDictionaryCallClosureArgument(type));

    // Called where the retain has just been emitted, in the branch that takes it.
    private bool KeepCallCellParameterRetain(int retainedTemp, TypeRef type)
    {
        if (!KeepsCallCellParameterRetain(type))
        {
            return false;
        }

        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(type));
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(type), owned.Binders, ownedSlot);
        return true;
    }

    // The unchanged fields of the parameter a record update handed to such a call takes over
    // (`loop(i + 1)(Adv.adv(st with num = i)(st))`): the updated record is an arena cell as well. A
    // retain that waits for the parameter's placement takes its store away with it when the
    // parameter stays in the arena.
    private bool KeepCallCellUpdateFieldRetain(int loadedTemp, int retainedTemp, TypeRef type)
    {
        if (retainedTemp == loadedTemp || DefinitionOf(retainedTemp) is not IrInst.RcDup retain)
        {
            return false;
        }

        if (retain.RuntimeManaged)
        {
            return KeepCallCellParameterRetain(retainedTemp, type);
        }

        if (!KeepsCallCellParameterRetain(type) || !IsPendingTcoParameterAggregateRetain(retainedTemp))
        {
            return false;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        _ = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(type));
        _markerIterationUpdateFieldOwners.Add((TempNoteScopeKey, retainedTemp, ownedSlot));
        return true;
    }
}
