namespace Ashes.Semantics;

// A join that is a loop's answer, one arm of which answers a value the environment holds and another
// a parameter of the loop (`let recursive inner j a = if j == 2 then (if i % 2 == 0 then q else a)
// else inner(j + 1)(a)`): the exit hands a counted parameter to the caller with the reference the
// loop holds, so the caller owns what the function answers and releases it. The arm answering the
// captured value keeps the reference it took: answered borrowed, the value was released once by the
// caller and once by the scope it belongs to, and the next round read the freed cells. A join handed
// to the next round is not the answer, and the back edge takes its own reference there. A
// parameter of a type the loop does not own (a list of an element still open below it) is answered
// as the caller's, and the caller takes its own reference to the result, so the captured arm stays
// borrowed beside it
// (GRC_NO_LOOPANSWERCAPTUREDARM).
public sealed partial class Lowering
{
    private bool LoopAnswerOwnsItsCapturedArms(TcoContext tco, List<JoinArm> reaching, TypeRef answerType)
        => RuleSwitches.LOOPANSWERCAPTUREDARM
            && _joinIsLoopAnswer
            && RequiresRuntimeManagedChildCopy(answerType)
            && reaching.Exists(arm => arm.Store is { } store && ReadsLoopParameterOnly(store.Source, [.. tco.ParamSlots]));
}
