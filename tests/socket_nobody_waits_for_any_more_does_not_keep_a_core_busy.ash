// A socket stays in the scheduler's epoll set when the task that waited for it goes on. The client
// stays writable and the server's end readable, so every later wait ended at once and the program
// kept a core busy while it had nothing to do. It waits here for a connection that never comes; the
// processor time (in hundredths of a second) is read from the system where it has such a file.
// expect: waited 1200 ms, idle
import Ashes.IO
import Ashes.IO.File
import Ashes.Net.Tcp
import Ashes.Net.Tcp.Server
import Ashes.Task
import Ashes.Text
import Ashes.Collection.List
let recursive field fields (index: Int) =
    match fields with
        | [] -> 0
        | text :: rest ->
            if index == 0
            then
                match Ashes.Text.parseInt(text) with
                    | Ok(number) -> number
                    | Error(_) -> 0
            else field(rest)(index - 1)

let processorTime _unit =
    match Ashes.IO.File.open("/proc/self/stat") with
        | Error(_) -> 0
        | Ok(file) ->
            match Ashes.IO.File.readLine(file) with
                | None -> 0
                | Some(line) ->
                    let fields = Ashes.Text.split(line)(" ")
                    in field(fields)(13) + field(fields)(14)

let second listener =
    async(match await Ashes.Net.Tcp.Server.accept(listener) with
        | Error(message) -> message
        | Ok(_) -> "a connection nobody made")

let patience =
    async(let _ = await Ashes.Task.sleep(1200)
    in "waited 1200 ms")

let run (port: Int) =
    async(match await Ashes.Net.Tcp.Server.listen(port) with
        | Error(message) -> message
        | Ok(listener) ->
            match await Ashes.Net.Tcp.connect("127.0.0.1")(port) with
                | Error(message) -> message
                | Ok(client) ->
                    match await Ashes.Net.Tcp.Server.accept(listener) with
                        | Error(message) -> message
                        | Ok(server) ->
                            match await Ashes.Net.Tcp.send(client)("ping") with
                                | Error(message) -> message
                                | Ok(_) ->
                                    match await Ashes.Net.Tcp.receive(server)(2) with
                                        | Error(message) -> message
                                        | Ok(_) ->
                                            match await Ashes.Task.race([second(listener), patience]) with
                                                | Error(message) -> message
                                                | Ok(text) -> text)

let text =
    match 48748
    |> run
    |> Ashes.Task.run with
        | Ok(answer) -> answer
        | Error(message) -> message

Ashes.IO.print(text + (if processorTime(Unit) < 25
then ", idle"
else ", busy"))
