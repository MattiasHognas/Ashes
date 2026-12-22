using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool LoopOwnedSuccessorCallsRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPOWNEDSUCCESSORCALLS") is null;

    // The loop body's calls whose result the loop keeps in an owned call-result slot, whatever the
    // callee (`setInt(i)(label(i))(m)`, a call of the closure `setInt(i)(label(i))` returns): such a
    // result holds a reference of its own to everything it keeps, so a successor built from it
    // names none of the parts handed to the call bare.
    private HashSet<Expr.Call>? LoopOwnedSuccessorCalls(TcoContext loop)
        => LoopOwnedSuccessorCallsRuleEnabled ? _loopOwnedSlotCalls.GetValueOrDefault(loop) : null;
}
