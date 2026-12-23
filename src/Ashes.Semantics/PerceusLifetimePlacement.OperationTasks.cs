namespace Ashes.Semantics;

/// <summary>
/// A runtime operation's task reads its texts (the text of a send, the url and body of an HTTP
/// request, the host of a connect or handshake, a certificate and key) while it runs, which is
/// after the instruction creating it: once the task is awaited, run, or stepped by a combinator.
/// The task therefore holds the owner of each text as a borrow does, and so does whatever the task
/// is handed to (a spawned copy, an `all` or `race` over a list holding it, a forked or joined
/// handle). The owner's release lands behind the last use of the task, an `await` of it included,
/// instead of right behind its creation, where a pending send read freed bytes
/// (GRC_NO_OPERATIONTASKKEEPSTEXT).
/// </summary>
internal static partial class PerceusLifetimePlacement
{
    private static readonly bool OperationTaskKeepsTextEnabled =
        Environment.GetEnvironmentVariable("GRC_NO_OPERATIONTASKKEEPSTEXT") is null;

    private static bool PropagateOperationTaskAlias(IrInst instruction, HashSet<int> aliases)
    {
        if (!OperationTaskKeepsTextEnabled)
        {
            return false;
        }

        (int target, int first, int second) = instruction switch
        {
            IrInst.CreateTcpSendTask send => (send.Target, send.TextTemp, -1),
            IrInst.CreateTlsSendTask send => (send.Target, send.TextTemp, -1),
            IrInst.CreateHttpGetTask get => (get.Target, get.UrlTemp, -1),
            IrInst.CreateHttpPostTask post => (post.Target, post.UrlTemp, post.BodyTemp),
            IrInst.CreateTcpConnectTask connect => (connect.Target, connect.HostTemp, -1),
            IrInst.CreateTlsConnectTask connect => (connect.Target, connect.HostTemp, -1),
            IrInst.CreateTlsHandshakeTask handshake => (handshake.Target, handshake.HostTemp, -1),
            IrInst.CreateTlsServerHandshakeTask handshake => (handshake.Target, handshake.CertTemp, handshake.KeyTemp),
            IrInst.SpawnTask spawn => (spawn.Target, spawn.TaskTemp, -1),
            IrInst.AsyncAll all => (all.Target, all.TaskListTemp, -1),
            IrInst.AsyncRace race => (race.Target, race.TaskListTemp, -1),
            IrInst.ForkScopedTask fork => (fork.Target, fork.TaskTemp, -1),
            IrInst.JoinScopedTask join => (join.Target, join.HandleTemp, -1),
            _ => (-1, -1, -1),
        };
        return target >= 0
            && (aliases.Contains(first) || aliases.Contains(second))
            && aliases.Add(target);
    }
}
