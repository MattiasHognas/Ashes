namespace Ashes.Semantics;

// `let a = (match mks(i) with | x :: _ -> x + "." | _ -> st) in pong(i + 1)(n)(a)`, in a function of
// a group lowered as a dispatch loop: the arm's concatenation is built in the arm's arena window and
// copied out of it into a counted string when the arm's scope closes. The loop's string promotion,
// which runs once the loop's parameters are placed, saw the concatenation reach the state parameter
// through the copy's slot and made it a counted string itself: the copy then took a second counted
// string out of it and nothing released the first, one text each round. A concatenation such a copy
// reads without first testing how it is held stays in the arena, where the window's close reclaims
// it (GRC_NO_COPIEDOUTCONCATSTAYSARENA).
public sealed partial class Lowering
{
    // The temps a counting copy reads unconditionally: the source of each copy-out into a counted
    // value that no representation test of the same temp guards.
    private HashSet<int> UnconditionallyCopiedOutTemps(bool[] reachableInstructions)
    {
        HashSet<int> copied = [];
        if (!RuleSwitches.COPIEDOUTCONCATSTAYSARENA)
        {
            return copied;
        }

        HashSet<int> tested = [];
        for (int index = 0; index < _inst.Count; index++)
        {
            if (!reachableInstructions[index])
            {
                continue;
            }

            switch (_inst[index])
            {
                case IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization } copy:
                    copied.Add(copy.SrcTemp);
                    break;
                case IrInst.IsReferenceCounted test:
                    tested.Add(test.SourceTemp);
                    break;
                default:
                    break;
            }
        }

        copied.ExceptWith(tested);
        return copied;
    }
}
