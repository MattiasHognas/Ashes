namespace Ashes.Semantics;

// A newly produced counted string passed straight to a capability operation
// (`Trace.note(tx(i))` with `tx` returning a counted text). The arm borrows the operation's
// arguments: the perform site calls it with no ownership word, and a post the arm leaves takes a
// reference of its own to whatever it captures while the performing function still holds the
// arguments. A string bound by a `let` is released by its scope; one passed straight from a call
// had no owner, so one text stayed live per perform. The perform site releases it once the arm's
// result is settled and its post is collected. A result that cannot hold a string holds nothing of
// it, and a string result is either a string of its own or the argument itself, which is then kept
// (GRC_NO_PERFORMFRESHSTRINGARGUMENT).
public sealed partial class Lowering
{
    private void ReleaseFreshStringArgumentsOfPerform(List<int> argumentTemps, int resultTemp, TypeRef resultType)
    {
        TypeRef result = Prune(resultType);
        bool resultIsString = result is TypeRef.TStr;
        if (!RuleSwitches.PERFORMFRESHSTRINGARGUMENT
            || !GeneralRcEnabled
            || _inCoroutineBody
            || (!resultIsString && TypeMayHoldString(result, [])))
        {
            return;
        }

        foreach (int argumentTemp in argumentTemps)
        {
            if (_tempOwnershipFacts.GetValueOrDefault(argumentTemp) is not
                {
                    Representation: LoweredTempRepresentation.RuntimeRc,
                    Ownership: LoweredTempOwnershipKind.NewlyProduced,
                    Type: { } argumentType,
                }
                || Prune(argumentType) is not TypeRef.TStr)
            {
                continue;
            }

            if (!resultIsString)
            {
                ReleaseConsumedOwnedOperand(argumentTemp);
                continue;
            }

            string keptLabel = NewLabel("perform_result_is_argument");
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, resultTemp, argumentTemp));
            int notSameTemp = NewTemp();
            int oneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(oneTemp, 1));
            Emit(new IrInst.XorInt(notSameTemp, sameTemp, oneTemp));
            Emit(new IrInst.JumpIfFalse(notSameTemp, keptLabel));
            ReleaseConsumedOwnedOperand(argumentTemp);
            Emit(new IrInst.Label(keptLabel));
        }
    }
}
