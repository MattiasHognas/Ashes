namespace Ashes.Semantics;

/// <summary>
/// The head of a recursive producer's cell that a closure's call answered with
/// (<c>f(1) :: gwalk(rest)(acc)</c>) is taken over where it is counted. A closure whose body is not
/// compiled to build its result counted may still answer with a counted value it only reads: one
/// returning a tuple it captured (<c>given (x) -> st</c>), <c>st</c> being on some paths the counted
/// argument a call in the enclosing function was handed. The cell took that reference for its own
/// and the enclosing function released it as well. The closure's header says whether its result is
/// handed over; a counted result of any other closure gets a reference of its own
/// (<c>GRC_NO_PRODUCERHEADFROMBORROWINGCLOSURE</c>).
/// </summary>
public sealed partial class Lowering
{
    // Jumps to the label where the closure whose call made the value does not hand its result over.
    private void EmitSkipUnlessClosureHandsOver(int resultTemp, string skipLabel)
    {
        if (System.Environment.GetEnvironmentVariable("GRC_NO_PRODUCERHEADFROMBORROWINGCLOSURE") is null
            && DefinitionOf(resultTemp) is IrInst.CallClosure call)
        {
            Emit(new IrInst.JumpIfFalse(EmitClosureReturnsRuntimeManagedFlag(call.ClosureTemp), skipLabel));
        }
    }
}
