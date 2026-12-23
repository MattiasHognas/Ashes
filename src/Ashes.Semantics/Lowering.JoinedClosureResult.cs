using Ashes.Frontend;

namespace Ashes.Semantics;

// A function returning a closure it matched out of a list in one branch and a closure literal in
// another (`match fs with | [] -> given (k) -> num(k) | f :: tail -> if n == 0 then f else ..`)
// returned a counted closure holding a reference of its own on the first path and an arena closure
// on the second. The join counted as an arena value, so no caller released the reference. When the
// type is admitted to reference-counted data the literal is copied onto the counted heap at the
// return: the result is then counted, and the caller's, on every path
// (GRC_NO_JOINEDCLOSURERESULTCOPY).
public sealed partial class Lowering
{
    private int OwnJoinedClosureResult(int bodyTemp, TypeRef resultType)
    {
        bool retained = false;
        bool literal = false;
        List<IrInst.StoreLocal> borrowedArms = [];
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_JOINEDCLOSURERESULTCOPY") is not null
            || _inCoroutineBody
            || resultType is not TypeRef.TFun
            || IsRuntimeManagedResultTemp(bodyTemp)
            || ContainsUnresolvedLayoutType(resultType, [])
            || !JoinsRetainedAndLiteralClosures(bodyTemp, ref retained, ref literal, borrowedArms, 0)
            || !retained
            || !(literal || borrowedArms.Count > 0)
            || !IsClosureDataAdmissible(resultType))
        {
            return -1;
        }

        RetainBorrowedJoinArms(borrowedArms);
        GiveKeptJoinArmsUpToJoinedResult(bodyTemp);
        _resultCopyOwnsClosureCaptures = true;
        _admittedClosureResultCopied = true;
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        string copyLabel = NewLabel("joined_closure_result_copy");
        string doneLabel = NewLabel("joined_closure_result_done");
        EmitSkipUnlessPresent(bodyTemp, doneLabel);
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, bodyTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        AnswerCallerWithClosureCopy();
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, bodyTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        AnswerCallerWithClosureCopy();
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp, type: resultType);
        return resultTemp;
    }

    // A branch returning a closure the function only borrows (`[] -> other`, `other` a parameter)
    // takes a reference of its own where it stores the closure into the join. The other branches may
    // return that same closure retained, so the return could not tell them apart.
    private void RetainBorrowedJoinArms(List<IrInst.StoreLocal> borrowedArms)
    {
        foreach (IrInst.StoreLocal arm in borrowedArms)
        {
            int index = _inst.FindIndex(instruction => ReferenceEquals(instruction, arm));
            InsertEmitted(index, () =>
            {
                string skipLabel = NewLabel("joined_closure_borrowed_arm");
                EmitSkipUnlessReferenceCounted(arm.Source, skipLabel);
                Emit(new IrInst.RcDup(NewTemp(), arm.Source, RuntimeManaged: true));
                Emit(new IrInst.Label(skipLabel));
            });
        }
    }

    private bool IsBorrowedClosureRead(int temp)
        => DefinitionOf(temp) switch
        {
            IrInst.LoadEnv => true,
            IrInst.LoadLocal { Slot: int slot } => slot == 1 || _borrowedResultLoop?.ParamSlots.Contains(slot) == true,
            _ => false,
        };

    // Every value reaching the temp through joins is a closure retained for it, a closure literal
    // whose copy owns each of its captures, a closure the function borrows, or the zero of an arm
    // that cannot complete.
    private bool JoinsRetainedAndLiteralClosures(int temp, ref bool retained, ref bool literal, List<IrInst.StoreLocal> borrowedArms, int depth)
    {
        switch (DefinitionOf(temp))
        {
            case IrInst.RcDup { RuntimeManaged: true } when !StoredIntoOwnedSlot(temp):
                retained = true;
                return true;
            case IrInst.LoadConstInt { Value: 0 }:
                return true;
            case { } definition when IsSelfOwningClosureLiteral(definition):
                literal = true;
                return true;
            case IrInst.LoadLocal { Slot: int slot } when depth < 16:
                bool stored = false;
                foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList())
                {
                    stored = true;
                    if (IsBorrowedClosureRead(store.Source))
                    {
                        borrowedArms.Add(store);
                        // A counted closure parameter of the loop is released by the exit, so the
                        // reference this branch takes has to reach the caller.
                        retained |= DefinitionOf(store.Source) is IrInst.LoadLocal { Slot: int borrowed }
                            && _borrowedResultLoop?.IsRuntimeManagedClosureSlot(borrowed) == true;
                    }
                    else if (!JoinsRetainedAndLiteralClosures(store.Source, ref retained, ref literal, borrowedArms, depth + 1))
                    {
                        return false;
                    }
                }

                return stored;
            default:
                return false;
        }
    }

    // An arm of the join that owns its closure (a part matched out of a call's result and retained
    // for the join, `match op(i) with | Some(x) -> x | None -> st`) is kept in an owned slot by the
    // mixed join, which promises its reader nothing. The return taking the join for the caller's
    // counts that same reference as the result's: left in the slot too, it was released at the
    // return under the caller. The slot gives the result up (GRC_NO_JOINEDCLOSURERESULTTAKESKEPTARM).
    private void GiveKeptJoinArmsUpToJoinedResult(int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_JOINEDCLOSURERESULTTAKESKEPTARM") is not null)
        {
            return;
        }

        foreach (int slot in _mixedJoinOwnedClosureSlots.Where(kept => ReferenceEquals(kept.Body, _inst)).Select(kept => kept.Slot).ToList())
        {
            string otherLabel = NewLabel("joined_result_other_than_kept_arm");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
            EmitClearSlot(slot);
            Emit(new IrInst.Label(otherLabel));
        }
    }
}
