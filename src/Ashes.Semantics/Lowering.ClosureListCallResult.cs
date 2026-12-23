namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ClosureListCallResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURELISTCALLRESULT") is null;

    private static bool UnsignalledClosureCallListResultRawEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_UNSIGNALLEDCLOSURECALLLISTRAW") is null;

    // The list a call's result is copied out as, element by element, onto the reference-counted
    // heap, or null when it is not. A generic list builder's result, or one whose callee says at run
    // time where it put it, is copied when each element can be. So is a list of closures of a type
    // admitted to reference-counted data, whatever the callee: `one (f) = [f]` stores the closure it
    // was handed in an arena cell, and when the argument was a fresh counted closure only the
    // caller's reference kept it, which the caller could not release while the result still read it.
    // Every closure of an admitted type has a complete counted copy, so the copy takes a reference to
    // a counted element and copies an arena one through its environment normalizer, and the caller's
    // argument is then released like any other behind a deep copy. The copy stops at the first
    // counted cell and links it, retained, as its tail (`shareCountedSuffix`): a list consed onto a
    // counted one (`f :: rest`, threaded through a loop) copies its new cells only, where a whole
    // copy per call made such a loop quadratic.
    private TypeRef.TList? DeepCopiedCallResultList(TypeRef callResultType, bool calleeResultElementIsGeneric, int runtimeManagedResultFlagTemp, out bool shareCountedSuffix, int resultTemp = -1)
    {
        shareCountedSuffix = false;
        if (Prune(callResultType) is not TypeRef.TList list || CanArenaReset(Prune(list.Element)))
        {
            return null;
        }

        if ((calleeResultElementIsGeneric || runtimeManagedResultFlagTemp >= 0 || (_closureListCellMaskTemp >= 0 && IsCountedListHandOverType(list)))
            && CanEmitRuntimeManagedListElementDeepCopy(list.Element))
        {
            return list;
        }

        shareCountedSuffix = true;
        return ClosureListCallResultRuleEnabled
            && Prune(list.Element) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && ClosureListHeadRuleEnabled
            && IsClosureDataAdmissible(function)
            && !IsUnsignalledClosureCallResult(resultTemp, runtimeManagedResultFlagTemp)
                ? list
                : null;
    }

    // A closure call's result with no signal from its callee: no returns flag and no hand-over
    // mask. The copy could only retain a counted result whole, which leaves the reference the
    // callee may have handed over unreleased, or take it over, which double-releases a borrowed
    // one the callee passed through. The result goes on raw, to whichever owner the caller stores
    // it in, as it did before the copy existed.
    private bool IsUnsignalledClosureCallResult(int resultTemp, int runtimeManagedResultFlagTemp)
        => UnsignalledClosureCallListResultRawEnabled
            && resultTemp >= 0
            && runtimeManagedResultFlagTemp < 0
            && _closureListCellMaskTemp < 0
            && DefinitionOf(resultTemp) is IrInst.CallClosure;
}
