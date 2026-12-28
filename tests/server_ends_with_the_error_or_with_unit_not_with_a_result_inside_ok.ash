// A server's lifecycle is a Task(Str, Unit): Ok(Unit) for a stop, Error for a server that could not
// run. It succeeded with the Result it had computed, so a failure came out as Ok(Error(..)), and a
// program that asks only for Ok took it for a clean stop; the annotation below did not compile. The
// second server stops itself behind its first wait.
// expect: tls Error tls certificate: Ashes.IO.File.readText() failed|stopped Ok
import Ashes.IO
import Ashes.Net.Tcp
import Ashes.Net.Tcp.Server
import Ashes.Net.Tls
import Ashes.Net.Tls.Server
import Ashes.Task
import Ashes.Text
let ended (name: Str) (result: Result(Str, Unit)) =
    match result with
        | Ok(_) -> name + " Ok"
        | Error(message) -> name + " Error " + message

let hangUp session = Ashes.Net.Tls.close(session)

let withoutCertificate =
    hangUp
    |> Ashes.Net.Tls.Server.serveTls(48749)("no such file")("nor this")
    |> Ashes.Task.run

let stopSoon =
    async(let _ = await Ashes.Task.sleep(50)
    in Stop.stop(Unit))

let stopping =
    async(let _ = Ashes.Task.spawn(stopSoon)
    in
        match await Ashes.Net.Tcp.Server.serveParallel(48749)(1)(given (client) -> Ashes.Net.Tcp.close(client)) with
            | Error(message) -> ended("stopped")(Error(message))
            | Ok(value) -> ended("stopped")(Ok(value)))

let stopped =
    match Ashes.Task.run(stopping) with
        | Error(message) -> message
        | Ok(text) -> text

Ashes.IO.print(ended("tls")(withoutCertificate) + "|" + stopped)
