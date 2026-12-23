namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool AwaitedOperationTextEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_AWAITEDOPERATIONTEXT") is null;

    // The texts a runtime operation reads while its task runs, when the operation is the operand
    // of the await itself: the task is complete once the await returns, so a text nothing else
    // owns ends there. A task bound or passed on first may run later, and its texts are left alone.
    private int[] TextsOfAwaitedOperation(int taskTemp)
    {
        if (!AwaitedOperationTextEnabled || _inst.Count == 0)
        {
            return [];
        }

        return _inst[^1] switch
        {
            IrInst.CreateTcpSendTask send when send.Target == taskTemp => [send.TextTemp],
            IrInst.CreateTlsSendTask send when send.Target == taskTemp => [send.TextTemp],
            IrInst.CreateHttpGetTask get when get.Target == taskTemp => [get.UrlTemp],
            IrInst.CreateHttpPostTask post when post.Target == taskTemp => [post.UrlTemp, post.BodyTemp],
            IrInst.CreateTcpConnectTask connect when connect.Target == taskTemp => [connect.HostTemp],
            IrInst.CreateTlsConnectTask connect when connect.Target == taskTemp => [connect.HostTemp],
            IrInst.CreateTlsHandshakeTask handshake when handshake.Target == taskTemp => [handshake.HostTemp],
            _ => [],
        };
    }

    // Released behind the await: a text live across the suspension is a saved temp the body
    // releases, which makes it the frame's while the task is suspended.
    private void ReleaseTextsOfAwaitedOperation(int[] textTemps)
    {
        foreach (int textTemp in textTemps.Distinct())
        {
            ReleaseConsumedOwnedOperand(textTemp);
        }
    }
}
