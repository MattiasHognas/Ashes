namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A parameter the body of an async helper's loop never reads is not captured by its coroutine: no
    // binding gives its type at the loop's entry nor behind the body, only the self call's argument
    // does. There it blocked its siblings (`go(i - 1)(sum + tx(i))(Hold("")(f))`): `sum`, counted at
    // the entry, went back to the arena at the self call and was counted again behind the body, while
    // the reads in between had been lowered for either, and the exit released a text its result still
    // named. Nothing can be read out of such a parameter, so it blocks nobody at the self call either;
    // its own placement there stays what its type allows (GRC_NO_UNREADASYNCLOOPPARAM).
    private static bool IsUnreadAsyncLoopParameter(TcoContext tco, int slot)
        => tco.CoroutineLoopFollowsContract
            && tco.UnreadParamSlots.Contains(slot)
            && Environment.GetEnvironmentVariable("GRC_NO_UNREADASYNCLOOPPARAM") is null;
}
