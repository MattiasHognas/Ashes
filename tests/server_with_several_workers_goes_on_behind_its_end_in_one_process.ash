// The workers a server forks end where their server ends: the program behind it goes on in the parent
// alone. Every worker returned from the server as well and did the rest of the program once more, and
// wrote again what had been buffered before the fork.
// expect: before|stopped 0|the rest
import Ashes.IO
import Ashes.Net.Tcp.Server
import Ashes.Task
import Ashes.Text
let stopLater =
    async(let _ = await Ashes.Task.sleep(100)
    in Stop.stop(Unit))

let served =
    async(match await Ashes.Net.Tcp.Server.forkWorkers(0)(4) with
        | Error(message) -> message
        | Ok(index) ->
            match await Ashes.Net.Tcp.Server.listen(0) with
                | Error(message) -> message
                | Ok(listener) ->
                    let _ =
                        if index == 0
                        then Ashes.Task.spawn(stopLater)
                        else Unit
                    in
                        match await Ashes.Net.Tcp.Server.accept(listener) with
                            | Error("__ashes_server_shutdown") -> "stopped " + Ashes.Text.fromInt(index)
                            | Error(message) -> message
                            | Ok(_) -> "a connection nobody made")

let _ = Ashes.IO.writeBuffered("before|")

let _answer =
    Ashes.IO.write(match Ashes.Task.run(served) with
        | Ok(text) -> text + "|"
        | Error(message) -> message + "|")

Ashes.IO.print("the rest")
