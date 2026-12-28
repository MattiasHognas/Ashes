// expect: pong, closed, refused, refused, open
// skip-on: win-x64
// tls-server: accept
// tls-expect: ping
// tls-send: pong
// A TLS session closed behind a call nobody proves to close it is closed once: a second close and a
// send answer an error, its connection is not freed again, and the file opened behind the first
// close stays open.
import Ashes.IO
import Ashes.IO.File
import Ashes.Net.Tls
import Ashes.Task
let ready r =
    match r with
        | Ok(v) -> v
        | Error(message) -> Ashes.IO.panic(message)

let shut (session: TlsSocket) =
    match (match await Ashes.Net.Tls.close(session) with
        | Ok(_) -> "closed"
        | Error(_) -> "refused")
    |> async
    |> Ashes.Task.run with
        | Ok(text) -> text
        | Error(message) -> message

let say (session: TlsSocket) =
    match (match await Ashes.Net.Tls.send(session)("late") with
        | Ok(_) -> "sent"
        | Error(_) -> "refused")
    |> async
    |> Ashes.Task.run with
        | Ok(text) -> text
        | Error(message) -> message

let maybeShut (session: TlsSocket) (keeps: Bool) =
    if keeps
    then "kept"
    else shut(session)

let opened (n: Int) =
    match Ashes.IO.File.open("/dev/null") with
        | Ok(file) -> file
        | Error(message) -> Ashes.IO.panic(message)

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let connected (n: Int) =
    (match await Ashes.Net.Tls.connect("localhost")(__TCP_PORT__) with
        | Error(message) -> Ashes.IO.panic(message)
        | Ok(session) ->
            let heard =
                match await Ashes.Net.Tls.send(session)("ping") with
                    | Error(message) -> message
                    | Ok(_) ->
                        match await Ashes.Net.Tls.receive(session)(64) with
                            | Error(message) -> message
                            | Ok(text) -> text
            in
                if heard == "pong"
                then session
                else Ashes.IO.panic(heard))
    |> async
    |> Ashes.Task.run
    |> ready

let talk keeps =
    (let session = connected(1)
    in
        let once = maybeShut(session)(keeps)
        in
            let file = opened(1)
            in
                let late = say(session)
                in
                    let again = shut(session)
                    in
                        "pong, " + once + ", " + late + ", " + again + ", " + (if state(file) == 1
                        then "open"
                        else "closed by somebody else"))

false
|> talk
|> Ashes.IO.print
