using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Ashes.Backend.Backends;
using Shouldly;
using TUnit.Core;

namespace Ashes.Tests;

public sealed class ExampleSocketFixtureTests
{
    [Test]
    public async Task Http_get_should_run_against_loopback_fixture()
    {
        const string source = """
Ashes.IO.print(match await Ashes.Net.Http.get("http://127.0.0.1:8080/") with
    | Ok(body) -> body
    | Error(err) -> err)
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 1,
            async client =>
            {
                var stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    var request = await ReadTextAsync(stream, 4096).ConfigureAwait(false);
                    request.ShouldContain("GET / HTTP/1.1");
                    request.ShouldContain("Host: 127.0.0.1");

                    var response = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nhello from http");
                    await stream.WriteAsync(response).ConfigureAwait(false);
                    await stream.FlushAsync().ConfigureAwait(false);
                }
            },
            expectedStdout: "hello from http\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Https_get_should_run_against_loopback_tls_fixture()
    {
        const string source = """
Ashes.IO.print(match await Ashes.Net.Http.get("https://localhost:8080/") with
    | Ok(body) -> body
    | Error(err) -> err)
""";

        await RunSourceWithTlsServerAsync(
            source,
            async stream =>
            {
                var request = await ReadTextAsync(stream, 4096).ConfigureAwait(false);
                request.ShouldContain("GET / HTTP/1.1");
                request.ShouldContain("Host: localhost");

                var response = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nhello from https");
                await stream.WriteAsync(response).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            },
            expectedStdout: "hello from https\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Async_all_should_preserve_input_order_for_http_tasks_against_loopback_fixture()
    {
        const string source = """
Ashes.IO.print(
    match await Ashes.Task.all([
        Ashes.Net.Http.get("http://127.0.0.1:8080/first"),
        Ashes.Net.Http.get("http://127.0.0.1:8080/second")
    ]) with
        | Error(err) -> err
        | Ok(responses) ->
            match responses with
                | a :: b :: [] -> a + "," + b
                | _ -> "bad-shape")
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 2,
            async client =>
            {
                var stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    var request = await ReadTextAsync(stream, 4096).ConfigureAwait(false);
                    var responseBody = request.Contains("GET /first HTTP/1.1", StringComparison.Ordinal)
                        ? "first"
                        : request.Contains("GET /second HTTP/1.1", StringComparison.Ordinal)
                            ? "second"
                            : "unexpected";

                    var response = Encoding.UTF8.GetBytes($"HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n{responseBody}");
                    await stream.WriteAsync(response).ConfigureAwait(false);
                    await stream.FlushAsync().ConfigureAwait(false);
                }
            },
            expectedStdout: "first,second\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Async_race_should_return_first_completed_http_task_against_loopback_fixture()
    {
        const string source = """
Ashes.IO.print(
    match await Ashes.Task.race([
        Ashes.Net.Http.get("http://127.0.0.1:8080/slow"),
        Ashes.Net.Http.get("http://127.0.0.1:8080/fast")
    ]) with
        | Ok(text) -> text
        | Error(err) -> err)
""";

        var fastResponded = new TaskCompletionSource();
        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 2,
            async client =>
            {
                var stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    var request = await ReadTextAsync(stream, 4096).ConfigureAwait(false);
                    var isSlow = request.Contains("GET /slow HTTP/1.1", StringComparison.Ordinal);

                    if (isSlow)
                    {
                        // Block until /fast has actually sent its response so the client deterministically
                        // observes /fast winning the race regardless of CI scheduling jitter.
                        await fastResponded.Task.WaitAsync(SocketTestConstants.SocketTimeout).ConfigureAwait(false);

                        // Never send a body for /slow. Hold the connection open until the client process
                        // exits (which closes the socket) so /fast is unambiguously the first — and only —
                        // completed task the runtime observes. This removes any reliance on a wall-clock gap.
                        await WaitForClientCloseAsync(stream).ConfigureAwait(false);
                        return;
                    }

                    var response = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nfast");
                    try
                    {
                        await stream.WriteAsync(response).ConfigureAwait(false);
                        await stream.FlushAsync().ConfigureAwait(false);
                    }
                    catch (IOException)
                    {
                        // The race loser's connection may have been closed by the client; ignore.
                    }

                    fastResponded.TrySetResult();
                }
            },
            expectedStdout: "fast\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Tcp_close_should_release_socket_and_allow_async_program_to_continue_against_loopback_fixture()
    {
        const string source = """
Ashes.IO.print(
    match await Ashes.Net.Tcp.connect("127.0.0.1")(8080) with
        | Error(err) -> err
        | Ok(sock) ->
            match await Ashes.Net.Tcp.close(sock) with
                | Ok(_) -> "cleanup-ok"
                | Error(err) -> err)
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 1,
            async client =>
            {
                var stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    await Task.Delay(200).ConfigureAwait(false);
                    var buffer = new byte[64];
                    var bytesRead = await stream.ReadAsync(buffer).ConfigureAwait(false);
                    bytesRead.ShouldBe(0);
                }
            },
            expectedStdout: "cleanup-ok\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Awaited_http_failure_should_propagate_error_through_async_program_against_loopback_fixture()
    {
        const string source = """
Ashes.IO.print(
    match await Ashes.Net.Http.get("http://127.0.0.1:8080/fail") with
        | Ok(response) -> "unreachable:" + response
        | Error(err) -> err)
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 1,
            async client =>
            {
                var stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    _ = await ReadTextAsync(stream, 4096).ConfigureAwait(false);
                    var response = Encoding.UTF8.GetBytes("HTTP/1.1 500 Internal Server Error\r\nConnection: close\r\n\r\nserver exploded");
                    await stream.WriteAsync(response).ConfigureAwait(false);
                    await stream.FlushAsync().ConfigureAwait(false);
                }
            },
            expectedStdout: "HTTP 500\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Tcp_connect_should_run_against_loopback_fixture()
    {
        const string source = """
Ashes.IO.print(match await Ashes.Net.Tcp.connect("127.0.0.1")(8080) with
    | Error(msg) -> msg
    | Ok(sock) ->
        match await Ashes.Net.Tcp.close(sock) with
            | Ok(_) -> "connected"
            | Error(msg) -> msg)
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 1,
            async _ =>
            {
                await Task.Delay(200).ConfigureAwait(false);
            },
            expectedStdout: "connected\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Tcp_send_should_run_against_loopback_fixture()
    {
        const string source = """
match await Ashes.Net.Tcp.connect("127.0.0.1")(8080) with
    | Error(msg) -> Ashes.IO.print(msg)
    | Ok(sock) ->
        match await Ashes.Net.Tcp.send(sock)("hello") with
            | Ok(n) -> Ashes.IO.print(n)
            | Error(msg) -> Ashes.IO.print(msg)
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 1,
            async client =>
            {
                var stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    var sent = await ReadTextAsync(stream, 64).ConfigureAwait(false);
                    sent.ShouldBe("hello");
                }
            },
            expectedStdout: "5\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Tcp_receive_should_run_against_loopback_fixture()
    {
        const string source = """
Ashes.IO.print(match await Ashes.Net.Tcp.connect("127.0.0.1")(8080) with
    | Error(msg) -> msg
    | Ok(sock) ->
        match await Ashes.Net.Tcp.receive(sock)(64) with
            | Ok(text) -> text
            | Error(msg) -> msg)
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 1,
            async client =>
            {
                var stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    var payload = Encoding.UTF8.GetBytes("hello-from-server");
                    await stream.WriteAsync(payload).ConfigureAwait(false);
                    await stream.FlushAsync().ConfigureAwait(false);
                }
            },
            expectedStdout: "hello-from-server\n").ConfigureAwait(false);
    }

    [Test]
    public async Task Tcp_close_should_run_against_loopback_fixture()
    {
        const string source = """
Ashes.IO.print(match await Ashes.Net.Tcp.connect("127.0.0.1")(8080) with
    | Error(msg) -> msg
    | Ok(sock) ->
        match await Ashes.Net.Tcp.close(sock) with
            | Ok(_) -> "closed"
            | Error(msg) -> msg)
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 1,
            async _ =>
            {
                await Task.Delay(200).ConfigureAwait(false);
            },
            expectedStdout: "closed\n").ConfigureAwait(false);
    }

    /// <summary>
    /// The server announces a record of 512 bytes, sends two of them and resets the connection: closing
    /// a socket with unread data (most of the client's greeting) and no linger sends a reset.
    /// </summary>
    [Test]
    public async Task Tls_connection_reset_inside_a_record_should_fail_the_handshake_with_the_reset()
    {
        const string source = """
Ashes.IO.print(match await Ashes.Net.Tls.connect("127.0.0.1")(8080) with
    | Ok(_) -> "connected"
    | Error(err) -> err)
""";

        await RunSourceWithServerAsync(
            source,
            expectedClientCount: 1,
            async client =>
            {
                await client.Client.ReceiveAsync(new byte[1]).ConfigureAwait(false);
                await client.Client.SendAsync(new byte[] { 0x16, 0x03, 0x03, 0x02, 0x00, 0x02, 0x00 }).ConfigureAwait(false);
                await Task.Delay(200).ConfigureAwait(false);
                ResetConnection(client);
            },
            expectedStdout: "Ashes TLS handshake failed: NET - Connection was reset by peer\n").ConfigureAwait(false);
    }

    /// <summary>
    /// A send whose connection was reset answers an error. The system's error number was taken for a
    /// number of bytes sent, so the rest of the record was written too, and a second write to such a
    /// connection raises SIGPIPE, which ended the program. A child of this process ignores that
    /// signal, so the program is compiled first and run with the signal set back to its default.
    /// </summary>
    [Test]
    public async Task Tls_send_after_the_peer_reset_the_connection_should_answer_an_error()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        string late = new('x', 1000);
        string source = $"""
Ashes.IO.print(match await Ashes.Net.Tls.connect("localhost")(8080) with
    | Error(err) -> err
    | Ok(sock) ->
        match await Ashes.Net.Tls.receive(sock)(64) with
            | Error(err) -> err
            | Ok(text) ->
                let _ = await Ashes.Task.sleep(600)
                in
                    match await Ashes.Net.Tls.send(sock)("{late}") with
                        | Error(err) -> text + ": " + err
                        | Ok(sent) -> text + ": sent " + Ashes.Text.fromInt(sent))
""";

        using var tlsHost = await TlsLoopbackTestHost.CreateAsync("localhost").ConfigureAwait(false);
        await RunWithDefaultSignalsAsync(source, tlsHost.Configure, client => GreetAndResetAsync(client, tlsHost), "go: Ashes TLS send failed\n").ConfigureAwait(false);
    }

    /// <summary>
    /// The first send after the reset takes the pending error; the second is the one that raised
    /// SIGPIPE and ended the program. Both answer an error, and the program goes on.
    /// </summary>
    [Test]
    public async Task Tcp_sends_after_the_peer_reset_the_connection_should_answer_errors()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        const string source = """
let show sent =
    match sent with
        | Error(err) -> err
        | Ok(count) -> "sent " + Ashes.Text.fromInt(count)

Ashes.IO.print(match await Ashes.Net.Tcp.connect("127.0.0.1")(8080) with
    | Error(err) -> err
    | Ok(sock) ->
        match await Ashes.Net.Tcp.receive(sock)(64) with
            | Error(err) -> err
            | Ok(text) ->
                let _ = await Ashes.Task.sleep(600)
                in
                    let first = await Ashes.Net.Tcp.send(sock)("first")
                    in
                        let second = await Ashes.Net.Tcp.send(sock)("second")
                        in text + ": " + show(first) + ", " + show(second))
""";

        await RunWithDefaultSignalsAsync(
            source,
            configure: null,
            async client =>
            {
                await client.Client.SendAsync(Encoding.UTF8.GetBytes("go")).ConfigureAwait(false);
                await Task.Delay(200).ConfigureAwait(false);
                ResetConnection(client);
            },
            "go: Ashes.Net.Tcp.send() failed, Ashes.Net.Tcp.send() failed\n").ConfigureAwait(false);
    }

    /// <summary>
    /// Compiles the program, then starts the binary through env with SIGPIPE set back to its default
    /// action: every child of a .NET process inherits it ignored, `ashes run` and its program included.
    /// </summary>
    private static async Task RunWithDefaultSignalsAsync(string source, Action<ProcessStartInfo>? configure, Func<TcpClient, Task> handleClientAsync, string expectedStdout)
    {
        using TcpListener listener = LoopbackPortLease.StartListener();
        string port = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Task<Exception?>? serverTask = null;
        (int exitCode, string stdout, string stderr) = await CompileAndRunWithDefaultSignalsAsync(
            source.Replace("8080", port, StringComparison.Ordinal),
            run =>
            {
                configure?.Invoke(run);
                serverTask = RunServerAsync(listener, expectedClientCount: 1, handleClientAsync);
            }).ConfigureAwait(false);
        Exception? serverException = await serverTask!.ConfigureAwait(false);
        serverException.ShouldBeNull(serverException?.ToString());
        exitCode.ShouldBe(0, stderr);
        stdout.ShouldBe(expectedStdout, stderr);
    }

    /// <summary>
    /// A child that has exited reads its input no longer: the first write to its pipe raised SIGPIPE.
    /// The text is dropped, as on Windows, and the signal does not reach the program later either.
    /// </summary>
    [Test]
    public async Task Process_writes_to_a_child_that_exited_should_let_the_program_go_on()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        const string source = """
let recursive feed child count =
    if count == 0
    then Ashes.IO.print("went on")
    else
        let _ = Ashes.IO.Process.writeStdin(child)("a line nobody reads\n")
        in feed(child)(count - 1)

match Ashes.IO.Process.spawn("/bin/sh")(["-c", "exit 7"]) with
    | Error(err) -> Ashes.IO.print(err)
    | Ok(child) ->
        let code = Ashes.IO.Process.waitForExit(child)
        in
            let _ = Ashes.IO.print(code)
            in feed(child)(3)
""";

        (int exitCode, string stdout, string stderr) = await CompileAndRunWithDefaultSignalsAsync(source, static _ => { }).ConfigureAwait(false);
        exitCode.ShouldBe(0, stderr);
        stdout.ShouldBe("7\nwent on\n", stderr);
    }

    /// <summary>
    /// The reader of a named pipe leaves after ten bytes, while the write still waits for room: the write
    /// answers what the pipe took and raises SIGPIPE nevertheless. The next one fails, which is the
    /// error writeText and writeBytes promise.
    /// </summary>
    [Test]
    public async Task File_writes_to_a_pipe_whose_reader_leaves_should_answer_an_error()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        string pipe = Path.Combine(Path.GetTempPath(), "ashes-tests", Guid.NewGuid().ToString("N") + ".pipe");
        string source = $$"""
let recursive grow count text =
    if count == 0
    then text
    else grow(count - 1)(text + text)

let afterReader write =
    match Ashes.IO.Process.spawn("/bin/sh")(["-c", "rm -f '{{pipe}}'; mkfifo '{{pipe}}' && echo ready && head -c 10 '{{pipe}}' >/dev/null"]) with
        | Error(err) -> Ashes.IO.print(err)
        | Ok(child) ->
            let _ = Ashes.IO.Process.readStdoutLine(child)
            in
                match write(Unit) with
                    | Ok(_) -> Ashes.IO.print("written")
                    | Error(err) -> Ashes.IO.print("Error " + err)

let text = grow(17)("abcdefgh")

let _first = afterReader(given (_) -> Ashes.IO.File.writeText("{{pipe}}")(text))
let _second = afterReader(given (_) -> Ashes.IO.File.writeBytes("{{pipe}}")(Ashes.Byte.fromText(text)))
Ashes.IO.print("went on")
""";

        try
        {
            (int exitCode, string stdout, string stderr) = await CompileAndRunWithDefaultSignalsAsync(source, static _ => { }).ConfigureAwait(false);
            exitCode.ShouldBe(0, stderr);
            stdout.ShouldBe("Error Ashes.IO.File.writeText() failed\nError Ashes.IO.File.writeText() failed\nwent on\n", stderr);
        }
        finally
        {
            TryDeleteFile(pipe);
        }
    }

    /// <summary>
    /// Standard output is a pipe made non-blocking, and its reader starts late: a write takes what fits
    /// and the next one is refused. The rest of the text was lost.
    /// </summary>
    [Test]
    public async Task Standard_output_that_takes_a_part_of_a_write_should_get_the_rest()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        const string source = """
let recursive grow count text =
    if count == 0
    then text
    else grow(count - 1)(text + text)

let recursive lines count =
    if count == 0
    then Unit
    else
        let _ = Ashes.IO.writeLine("a line")
        in lines(count - 1)

let _ = lines(20000)
Ashes.IO.write(grow(17)("abcdefgh"))
""";

        (int exitCode, string stdout, string stderr) = await CompileAndRunWithDefaultSignalsAsync(source, static run =>
        {
            string program = run.ArgumentList[^1];
            run.ArgumentList.Clear();
            foreach (string argument in (string[])["/bin/sh", "-c", "{ dd oflag=nonblock if=/dev/null status=none; \"$0\"; } | { sleep 1; wc -c; }", program])
            {
                run.ArgumentList.Add(argument);
            }
        }).ConfigureAwait(false);
        exitCode.ShouldBe(0, stderr);
        stdout.Trim().ShouldBe("1188576", stderr);
    }

    /// <summary>
    /// Another process holds the port, so the bind fails: the server's task ends with that error. It
    /// ended with Ok, the error inside it.
    /// </summary>
    [Test]
    public async Task Server_whose_port_is_taken_should_end_with_the_error()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using TcpListener listener = LoopbackPortLease.StartListener();
        string port = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string source = $"""
let ended name result =
    match result with
        | Ok(_) -> Ashes.IO.print(name + " stopped")
        | Error(err) -> Ashes.IO.print(name + " " + err)

let page _request = async(Ashes.Net.Http.Server.text(200)("ok"))

let _ = ended("tcp")(Ashes.Task.run(Ashes.Net.Tcp.Server.serveParallel({port})(1)(given (client) -> Ashes.Net.Tcp.close(client))))
ended("http")(Ashes.Task.run(Ashes.Net.Http.Server.serveParallel({port})(1)(page)))
""";

        (int exitCode, string stdout, string stderr) = await CompileAndRunWithDefaultSignalsAsync(source, static _ => { }).ConfigureAwait(false);
        exitCode.ShouldBe(0, stderr);
        stdout.ShouldBe("tcp Ashes.Net.Tcp.Server.listen() failed\nhttp Ashes.Net.Tcp.Server.listen() failed\n", stderr);
    }

    /// <summary>
    /// The port is bound before the workers are forked, so a taken one fails in one process. Every worker
    /// failed for itself and went on with the program, which wrote its output once for each.
    /// </summary>
    [Test]
    public async Task Server_with_several_workers_whose_port_is_taken_should_fail_once()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using TcpListener listener = LoopbackPortLease.StartListener();
        string port = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string source = $"""
let _served =
    match Ashes.Task.run(Ashes.Net.Tcp.Server.serveParallel({port})(4)(given (client) -> Ashes.Net.Tcp.close(client))) with
        | Ok(_) -> Ashes.IO.print("stopped")
        | Error(err) -> Ashes.IO.print("failed " + err)

Ashes.IO.print("the program goes on")
""";

        (int exitCode, string stdout, string stderr) = await CompileAndRunWithDefaultSignalsAsync(source, static _ => { }).ConfigureAwait(false);
        exitCode.ShouldBe(0, stderr);
        stdout.ShouldBe("failed Ashes.Net.Tcp.Server.listen() failed\nthe program goes on\n", stderr);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> CompileAndRunWithDefaultSignalsAsync(string source, Action<ProcessStartInfo> beforeRun)
    {
        string sourcePath = Path.Combine(Path.GetTempPath(), "ashes-tests", Guid.NewGuid().ToString("N") + ".ash");
        string programPath = Path.ChangeExtension(sourcePath, null);
        Directory.CreateDirectory(Path.GetDirectoryName(sourcePath)!);
        try
        {
            await File.WriteAllTextAsync(sourcePath, source).ConfigureAwait(false);
            ProcessStartInfo compile = await CliTestHost.CreateStartInfoAsync("compile", sourcePath, "-o", programPath).ConfigureAwait(false);
            (int compileExitCode, _, string compileStderr) = await RunCliAsync(compile, SocketTestConstants.CompileTimeout).ConfigureAwait(false);
            compileExitCode.ShouldBe(0, compileStderr);

            ProcessStartInfo run = new("/usr/bin/env") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            run.ArgumentList.Add("--default-signal=PIPE");
            run.ArgumentList.Add(programPath);
            beforeRun(run);
            return await RunCliAsync(run).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteFile(sourcePath);
            TryDeleteFile(programPath);
        }
    }

    private static async Task GreetAndResetAsync(TcpClient client, TlsLoopbackTestHost tlsHost)
    {
        using var stream = new SslStream(client.GetStream(), leaveInnerStreamOpen: true);
        await stream.AuthenticateAsServerAsync(tlsHost.ServerCertificate).WaitAsync(SocketTestConstants.TlsHandshakeTimeout).ConfigureAwait(false);
        await stream.WriteAsync(Encoding.UTF8.GetBytes("go")).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
        await Task.Delay(200).ConfigureAwait(false);
        ResetConnection(client);
    }

    private static void ResetConnection(TcpClient client)
    {
        client.LingerState = new LingerOption(true, 0);
        client.Client.Close();
    }

    private static async Task RunSourceWithTlsServerAsync(string source, Func<SslStream, Task> handleClientAsync, string expectedStdout)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), "ashes-tests", Guid.NewGuid().ToString("N") + ".ash");
        Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);

        try
        {
            await File.WriteAllTextAsync(tempPath, source).ConfigureAwait(false);
            await RunPathWithTlsServerAsync(tempPath, expectedClientCount: 1, handleClientAsync, expectedStdout).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private static async Task RunSourceWithServerAsync(string source, int expectedClientCount, Func<TcpClient, Task> handleClientAsync, string expectedStdout)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), "ashes-tests", Guid.NewGuid().ToString("N") + ".ash");
        Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);

        try
        {
            await File.WriteAllTextAsync(tempPath, source).ConfigureAwait(false);
            await RunPathWithServerAsync(tempPath, expectedClientCount, handleClientAsync, expectedStdout).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private static async Task RunPathWithServerAsync(string sourcePath, int expectedClientCount, Func<TcpClient, Task> handleClientAsync, string expectedStdout)
    {
        using TcpListener listener = LoopbackPortLease.StartListener();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var tempSourcePath = await CreatePortSpecificExampleAsync(sourcePath, port).ConfigureAwait(false);
        var startInfo = await CliTestHost.CreateStartInfoAsync("run", "--target", BackendFactory.DefaultForCurrentOS(), tempSourcePath).ConfigureAwait(false);

        try
        {
            var serverTask = RunServerAsync(listener, expectedClientCount, handleClientAsync);
            var (exitCode, stdout, stderr) = await RunCliAsync(startInfo).ConfigureAwait(false);
            var serverException = await serverTask.ConfigureAwait(false);

            var serverDiagnostic = serverException is null
                ? null
                : $"{serverException}{Environment.NewLine}exit={exitCode}{Environment.NewLine}stdout:{Environment.NewLine}{stdout}{Environment.NewLine}stderr:{Environment.NewLine}{stderr}";
            serverException.ShouldBeNull(serverDiagnostic);
            exitCode.ShouldBe(0, stderr);
            stdout.ShouldBe(expectedStdout, customMessage: stderr);
            stderr.ShouldBeEmpty();
        }
        finally
        {
            TryDeleteFile(tempSourcePath);
        }
    }

    private static async Task RunPathWithTlsServerAsync(string sourcePath, int expectedClientCount, Func<SslStream, Task> handleClientAsync, string expectedStdout)
    {
        using TcpListener listener = LoopbackPortLease.StartListener();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var tempSourcePath = await CreatePortSpecificExampleAsync(sourcePath, port).ConfigureAwait(false);
        using var tlsHost = await TlsLoopbackTestHost.CreateAsync("localhost").ConfigureAwait(false);
        var startInfo = await CliTestHost.CreateStartInfoAsync("run", "--target", BackendFactory.DefaultForCurrentOS(), tempSourcePath).ConfigureAwait(false);
        tlsHost.Configure(startInfo);

        try
        {
            var serverTask = TlsLoopbackTestHost.RunServerAsync(listener, expectedClientCount, tlsHost.ServerCertificate, handleClientAsync);
            var (exitCode, stdout, stderr) = await RunCliAsync(startInfo).ConfigureAwait(false);
            var serverException = await serverTask.WaitAsync(SocketTestConstants.SocketTimeout).ConfigureAwait(false);

            var serverDiagnostic = serverException is null
                ? null
                : $"{serverException}{Environment.NewLine}exit={exitCode}{Environment.NewLine}stdout:{Environment.NewLine}{stdout}{Environment.NewLine}stderr:{Environment.NewLine}{stderr}";
            serverException.ShouldBeNull(serverDiagnostic);
            exitCode.ShouldBe(0, stderr);
            stdout.ShouldBe(expectedStdout, customMessage: stderr);
            stderr.ShouldBeEmpty();
        }
        finally
        {
            TryDeleteFile(tempSourcePath);
        }
    }

    private static async Task<Exception?> RunServerAsync(TcpListener listener, int expectedClientCount, Func<TcpClient, Task> handleClientAsync)
    {
        try
        {
            var clients = new List<TcpClient>(expectedClientCount);

            try
            {
                for (var index = 0; index < expectedClientCount; index++)
                {
                    using var acceptCts = new CancellationTokenSource(SocketTestConstants.AcceptTimeout);
                    var client = await listener.AcceptTcpClientAsync(acceptCts.Token).ConfigureAwait(false);
                    client.ReceiveTimeout = (int)SocketTestConstants.SocketTimeout.TotalMilliseconds;
                    client.SendTimeout = (int)SocketTestConstants.SocketTimeout.TotalMilliseconds;
                    clients.Add(client);
                }

                await Task.WhenAll(clients.Select(handleClientAsync)).ConfigureAwait(false);
            }
            finally
            {
                foreach (var client in clients)
                {
                    client.Dispose();
                }
            }

            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(ProcessStartInfo startInfo)
        => RunCliAsync(startInfo, SocketTestConstants.ProcessExitTimeout);

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(ProcessStartInfo startInfo, TimeSpan timeout)
    {
        using var process = Process.Start(startInfo)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            try
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            throw new TimeoutException($"Compiled CLI process exceeded {timeout}.{Environment.NewLine}stdout:{Environment.NewLine}{stdout}{Environment.NewLine}stderr:{Environment.NewLine}{stderr}", ex);

        }

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static async Task WaitForClientCloseAsync(Stream stream)
    {
        var buffer = new byte[256];
        try
        {
            using var readCts = new CancellationTokenSource(SocketTestConstants.SocketTimeout);
            while (true)
            {
                var count = await stream.ReadAsync(buffer, readCts.Token).ConfigureAwait(false);
                if (count == 0)
                {
                    // The client closed its end of the connection (it exited after observing /fast win).
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The client did not close in time; tear down anyway so the server task can complete.
        }
        catch (IOException)
        {
            // Connection reset/closed by the client; treat as a normal teardown.
        }
    }

    private static async Task<string> ReadTextAsync(Stream stream, int maxBytes)
    {
        var buffer = new byte[maxBytes];
        var total = 0;
        byte[] headerTerminator = "\r\n\r\n"u8.ToArray();

        while (total < buffer.Length)
        {
            try
            {
                using var readCts = new CancellationTokenSource(SocketTestConstants.ReadChunkTimeout);
                var count = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), readCts.Token).ConfigureAwait(false);
                if (count == 0)
                {
                    break;
                }

                total += count;
                if (total >= headerTerminator.Length && buffer.AsSpan(0, total).IndexOf(headerTerminator) >= 0)
                {
                    break;
                }

                if (stream is NetworkStream networkStream && !networkStream.DataAvailable)
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (total > 0)
            {
                break;
            }
            catch (IOException) when (total > 0)
            {
                break;
            }
        }

        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    private static async Task<string> CreatePortSpecificExampleAsync(string examplePath, int port)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), "ashes-tests", Guid.NewGuid().ToString("N") + ".ash");
        Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
        var source = await File.ReadAllTextAsync(examplePath).ConfigureAwait(false);
        await File.WriteAllTextAsync(tempPath, source.Replace("8080", port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)).ConfigureAwait(false);
        return tempPath;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
