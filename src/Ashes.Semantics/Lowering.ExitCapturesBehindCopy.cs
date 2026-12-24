namespace Ashes.Semantics;

// A closure a loop's exit builds over a part of the counted parameter (`Fn(s, given (u) -> f(u) +
// "!")`) stores the part as it is when the value holding the closure is copied onto the counted
// heap, as the result or as an element of a counted tuple: the closure's type is admitted to counted
// data, so the copy takes a reference of its own to every capture ahead of the parameters' release.
// Settled at the exit all the same (SettleLoopExitClosureCaptures), a captured closure whose label
// has no arena copy was retained for the arena closure, which gives nothing up
// (GRC_NO_EXITCAPTUREBEHINDCOPY).
public sealed partial class Lowering
{
    // The environments of the arena closures such copies were made of, by function body.
    private readonly HashSet<(List<IrInst> Body, int Env)> _copiedClosureEnvironments = [];

    // The environments of closures copied with an arm for its join, which the rest of the exit may
    // still hand on in the arena beside the copy.
    private readonly HashSet<(List<IrInst> Body, int Env)> _joinCopiedClosureEnvironments = [];

    // An exit beside a round that hands on a counted value (`let r = if c then st else mk(i) in loop(i
    // + 1)(n)(r)`) is an arm copied for the join, ahead of the return
    // (GRC_NO_EXITCAPTUREBEHINDARMCOPY).
    private void NoteClosureEnvironmentsOfJoinArm(int valueTemp, TypeRef type)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_EXITCAPTUREBEHINDARMCOPY") is null)
        {
            NoteCopiedClosureEnvironments(valueTemp, type, _tcoCtx, _joinCopiedClosureEnvironments);
        }
    }

    // Whether the arena value, or anything built or read out of it, may still be the result. A retain
    // or a copy is a value of its own.
    private bool ArenaValueReachesResult(int valueTemp, int bodyTemp)
    {
        HashSet<int> temps = [valueTemp];
        HashSet<int> slots = [];
        bool grew = true;
        while (grew && !temps.Contains(bodyTemp))
        {
            grew = false;
            foreach (IrInst instruction in _inst)
            {
                switch (instruction)
                {
                    case IrInst.StoreLocal store:
                        grew |= temps.Contains(store.Source) && slots.Add(store.Slot);
                        break;
                    case IrInst.LoadLocal load:
                        grew |= slots.Contains(load.Slot) && temps.Add(load.Target);
                        break;
                    case IrInst.StoreMemOffset store:
                        grew |= temps.Contains(store.Source) && temps.Add(store.BasePtr);
                        break;
                    case IrInst.SetAdtField field:
                        grew |= temps.Contains(field.Source) && temps.Add(field.Ptr);
                        break;
                    case IrInst.RcDup or IrInst.CopyOutClosure or IrInst.CopyOutArena or IrInst.CopyOutList or IrInst.IsReferenceCounted or IrInst.CmpIntEq or IrInst.CmpIntNe:
                        break;
                    default:
                        if (StateMachineTransform.GetUsedTemps(instruction).Any(temps.Contains))
                        {
                            foreach (int target in StateMachineTransform.GetDefinedTemps(instruction))
                            {
                                grew |= temps.Add(target);
                            }
                        }

                        break;
                }
            }
        }

        return temps.Contains(bodyTemp);
    }

    private void NoteCopiedClosureEnvironments(int valueTemp, TypeRef type, TcoContext? tco)
        => NoteCopiedClosureEnvironments(valueTemp, type, tco, _copiedClosureEnvironments);

    private void NoteCopiedClosureEnvironments(int valueTemp, TypeRef type, TcoContext? tco, HashSet<(List<IrInst> Body, int Env)> copied)
    {
        if (tco is null
            || Environment.GetEnvironmentVariable("GRC_NO_EXITCAPTUREBEHINDCOPY") is not null
            || ContainsUnresolvedLayoutType(type, []))
        {
            return;
        }

        List<TypeRef> functions = [];
        AddFunctionPartTypes(type, functions, new HashSet<string>(StringComparer.Ordinal));
        if (functions.Count == 0 || !functions.TrueForAll(IsClosureTypeAdmitted))
        {
            return;
        }

        ResultCellReach reach = new(_inst, [.. tco.ParamSlots]);
        foreach (int environment in reach.EnvironmentsOf(reach.CellsHeldBy([valueTemp])))
        {
            _ = copied.Add((_inst, environment));
        }
    }

    // The result a closure itself (`let w = ((given (u) -> st(u) + "."), i) in match w with | (a, _)
    // -> a`): whatever arena closure it is, its copy is made by the normalizer of the closure's label,
    // which takes a reference of its own to every capture (GRC_NO_EXITCLOSUREBEHINDCOPY).
    private void NoteCopiedClosureResult(int bodyTemp, TcoContext? tco)
    {
        if (tco is null
            || Environment.GetEnvironmentVariable("GRC_NO_EXITCAPTUREBEHINDCOPY") is not null
            || Environment.GetEnvironmentVariable("GRC_NO_EXITCLOSUREBEHINDCOPY") is not null)
        {
            return;
        }

        ResultCellReach reach = new(_inst, [.. tco.ParamSlots]);
        foreach (int cell in reach.CellsHeldBy([bodyTemp]))
        {
            if (DefinitionOf(cell) is IrInst.MakeClosure { RuntimeManaged: false } closure
                && HasSoundClosureNormalizer(closure.FuncLabel)
                && IsEnvironmentOwnedWhenCopiedLabel(closure.FuncLabel))
            {
                _ = _copiedClosureEnvironments.Add((_inst, closure.EnvPtrTemp));
            }
        }
    }

    // The same for a closure that is the result itself, read back out of a pair or a constructor the
    // exit built (`let w = ((given (u) -> st(u) + "."), i) in match w with | (a, _) -> a`): its copy
    // holds a reference of its own to the captured parameter, and one more for the arena closure had
    // no owner (GRC_NO_EXITCAPTUREOFCOPIEDCLOSURE).
    private void NoteCopiedClosureResult(int bodyTemp, TypeRef resultType, TcoContext? tco)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_EXITCAPTUREOFCOPIEDCLOSURE") is null
            && Prune(resultType) is TypeRef.TFun)
        {
            NoteCopiedClosureEnvironments(bodyTemp, resultType, tco);
        }
    }

    // Whether every closure storing the capture was copied so.
    private bool IsRetainedByCopiedClosure(LoopExitClosureCapture capture, int bodyTemp)
    {
        List<int> environments = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.Source == capture.CaptureTemp).Select(store => store.BasePtr)];
        return environments.Count > 0
            && environments.TrueForAll(environment => _copiedClosureEnvironments.Contains((_inst, environment))
                || (_joinCopiedClosureEnvironments.Contains((_inst, environment)) && !ArenaValueReachesResult(environment, bodyTemp)));
    }
}
