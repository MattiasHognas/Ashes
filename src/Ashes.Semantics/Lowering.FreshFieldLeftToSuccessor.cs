namespace Ashes.Semantics;

/// <summary>
/// A fresh counted value written into an arena cell inside a loop (<c>match Jobs(churn(k)([])) with
/// | Jobs(js) -> loop(i + 1)(n)(Jobs(js) :: acc)</c>, <c>let w = Two(h)(append(churn(1)([]))(t)) in
/// loop(i + 1)(n)(w)</c>) waits in an owned slot holding one turn's value. The back edge releases
/// it and clears the slot where no successor can hold it. Where one may (a part matched out of the
/// cell and put into another, a tail the next turn reads), the value stayed in the slot and the
/// next turn's store lost it: one value a turn. What the slot still holds when it is stored again
/// is moved onto a list beside the loop, one cell a turn, released when the function returns or
/// handed on with a result reaching the value. A slot with a predecessor of its own (the field of
/// a cell that replaces its parameter) is left to that rule
/// (<c>GRC_NO_FRESHFIELDLEFTTOSUCCESSOR</c>).
/// </summary>
public sealed partial class Lowering
{
    private void KeepFreshFieldLeftToSuccessor(int ownedSlot, int predecessorSlot, TypeRef fieldType, int valueTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_FRESHFIELDLEFTTOSUCCESSOR") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || predecessorSlot >= 0
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is null
            || fieldType is TypeRef.TFun
            || ReachesNonRegularType(fieldType))
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, ownedSlot));
        KeepOwnerBehindArenaValue(heldTemp, fieldType, valueTemp);
    }
}
