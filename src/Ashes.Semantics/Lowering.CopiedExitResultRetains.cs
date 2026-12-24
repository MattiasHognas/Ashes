namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The return copies a loop's result onto the reference-counted heap when it reaches values the
    // function owns, and the copy takes a reference to every counted part. An exit that built the
    // result in the arena (`if n <= 0 then t else if n == 7 then (c, a) else ..`, `then
    // All([last])([])([])`) took one of its own to each parameter it stored, which the arena value
    // never gives up. Each such value is copied whenever it is the result, whatever the loop's other
    // exits answer, so its retains are withdrawn; the parameters are released behind the copy
    // (GRC_NO_COPIEDEXITRESULTRETAINS). The loop's entry sets a closure parameter's flag to zero
    // while the closure is the caller's, which releases nothing: only the body counts.
    private void WithdrawExitRetainsOfCopiedResult(int bodyTemp, TcoContext? loopTco)
    {
        if (loopTco is not null && Environment.GetEnvironmentVariable("GRC_NO_COPIEDEXITRESULTRETAINS") is null)
        {
            WithdrawLoopParameterRetainsOfCopiedCells(bodyTemp, LoopParametersOf(loopTco), resultCopy: true, bodyLabel: loopTco.BodyLabel);
            SettleReferencesOfCopiedExitCells(bodyTemp, loopTco);
        }
    }

    // The references the cells of a copied result hold: withdrawn where a parameter keeps the part,
    // released behind the copy where the cell took over a value of its own.
    private void SettleReferencesOfCopiedExitCells(int bodyTemp, TcoContext? loopTco)
    {
        WithdrawRetainsOfCellsReachedThroughLet(bodyTemp, loopTco);
        KeepOwnedJoinsBehindExitCells(bodyTemp, loopTco);
    }
}
