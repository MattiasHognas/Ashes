using Ashes.Frontend;

namespace Ashes.Semantics;

// A generic function returning, beside a value of unresolved type, the closure another function
// returned over a list it owns (`let names = ... in (x, delayList(names))`). The tuple-parts
// protocol replaces an arena closure by its counted copy and releases the owned values behind it
// (Lowering.TupleClosureResultParts.cs), but knew only a closure built in the function itself, so the
// list was left to nobody. A closure a known function returned is taken the same way when that
// function builds it only in the arena and the closure's normalizer copies every capture into a
// value the copy owns (GRC_NO_CALLRETURNEDCLOSUREPART).
public sealed partial class Lowering
{
    private static bool CallReturnedClosurePartEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CALLRETURNEDCLOSUREPART") is null;

    // The label of the function whose body produced a call's closure result, by the body lowered
    // and the result's temp.
    private readonly Dictionary<(List<IrInst> Body, int Temp), string> _closureResultCallees = [];

    private void NoteFinishingCallResult(Expr rootExpr, int argumentCount, int resultTemp, TypeRef resultType)
    {
        _finishingCallResultTemp = resultTemp;
        NoteResultOfReferencesBehindCall(resultTemp);
        LoadPartsBesideKeptOwners();
        if (!CallReturnedClosurePartEnabled
            || Prune(resultType) is not TypeRef.TFun
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return;
        }

        for (int applied = 1; applied < argumentCount; applied++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? next))
            {
                return;
            }

            label = next;
        }

        _closureResultCallees[(_inst, resultTemp)] = label;
    }

    private bool IsCopyableArenaClosureOfKnownCall(int temp)
        => _closureResultCallees.TryGetValue((_inst, ReturnedSingleStoreTemp(temp)), out string? callee)
            && _functionReturnedClosureLabels.TryGetValue(callee, out string? returned)
            && BuildsOnlyArenaClosuresOf(callee, returned)
            && HasSoundClosureNormalizer(returned)
            && IsEnvironmentOwnedWhenCopiedLabel(returned);

    // What the caller's instance makes a part (the string in `beside("a")(3)`) and the closure the
    // function hands over beside it: asked for the string alone, the function handed the closure to
    // a caller that did not know of it.
    private int[] WithCalleeClosureParts(int[] candidates, int[] calleeParts, TypeRef resultType)
        => CallReturnedClosurePartEnabled && Prune(resultType) is TypeRef.TTuple tuple
            ? [.. candidates.Union(calleeParts.Where(part => part < tuple.Elements.Count && IsAdmittedClosureElement(tuple.Elements[part]))).Order()]
            : candidates;

    // A request the copy of the caller's tuple settles: every part is one a release knows, and one at
    // least is a closure.
    private bool IsClosurePartsRequest(int[] parts, TypeRef.TTuple tuple)
        => parts.Length > 0
            && Array.Exists(parts, part => part < tuple.Elements.Count && IsAdmittedClosureElement(tuple.Elements[part]))
            && Array.TrueForAll(parts, part => part < tuple.Elements.Count
                && (IsAdmittedClosureElement(tuple.Elements[part]) || (CallReturnedClosurePartEnabled && IsTupleResultPartType(tuple.Elements[part]))));
}
