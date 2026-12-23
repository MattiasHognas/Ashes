using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A loop's successor written as a join whose arm builds a cell around a part of the old state
/// (<c>loop(i + 1)(n)(match st with | Fn(s, f) -> Plain(s) | Plain(s) -> Plain(s))</c>). The back
/// edge copies the arena cell onto the counted heap and releases the references the cell's
/// construction took, since nothing at the copy says which arm built the cell. The construction
/// took none for a part matched out of the parameter, which the argument of a self call is asked
/// to transfer only for a binding that owns its value: the part lost a reference and the back
/// edge's release of the old state freed it under the new one.
/// <para>
/// A cell built in such an arm takes a reference to the matched part it stores, as a cell bound by
/// a let on its way to the self call does (<c>GRC_NO_JOINSUCCESSORARMFIELD</c>).
/// </para>
/// </summary>
public sealed partial class Lowering
{
    // The loop whose self call's argument, a join, is being lowered.
    private TcoContext? _joinSuccessorArgumentLoop;

    private (int Temp, TypeRef Type) LowerJoinSuccessorArgument(TcoContext tco, Expr argument, Func<(int Temp, TypeRef Type)> lower)
    {
        TcoContext? saved = _joinSuccessorArgumentLoop;
        _joinSuccessorArgumentLoop = argument is Expr.If or Expr.Match
            && Environment.GetEnvironmentVariable("GRC_NO_JOINSUCCESSORARMFIELD") is null
                ? tco
                : null;
        try
        {
            return lower();
        }
        finally
        {
            _joinSuccessorArgumentLoop = saved;
        }
    }

    private bool StoresPartInJoinSuccessorArm(LoweredValueRequest request)
        => request.TransfersRuntimeManagedChildren
            && _joinSuccessorArgumentLoop is { } loop
            && ReferenceEquals(loop, _tcoCtx);
}
