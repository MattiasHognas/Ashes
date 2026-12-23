// tcp-server: accept
// tcp-send: hello
// file: socket_holder_probe.txt = x
// expect: hello closed
// A socket a function literal captured, with the function stored in an option, is closed when the
// option is gone, like a file. The descriptor it had is the lowest one, so a file opened afterwards
// gets it only when the socket was closed.
let hold port =
    match await Ashes.Net.Tcp.connect("127.0.0.1")(port) with
        | Error(_e) ->
            given (n) -> "fail"
        | Ok(sock) ->
            given (n) ->
                match await Ashes.Net.Tcp.receive(sock)(n) with
                    | Ok(text) -> text
                    | Error(_e) -> "fail"

let readOnce port =
    (let p =
        port
        |> hold
        |> Some
    in
        match p with
            | Some(f) -> f(64)
            | None -> "none")

let text = readOnce(__TCP_PORT__)

let state =
    match Ashes.IO.File.open("socket_holder_probe.txt") with
        | Error(_e) -> "no probe"
        | Ok(probe) ->
            match Ashes.IO.File.exists("/proc/self/fd/3") with
                | Ok(found) ->
                    let _ = Ashes.IO.File.readChunk(probe)(1)
                    in
                        if found
                        then "closed"
                        else "open"
                | Error(_e) -> "open"

Ashes.IO.print(text + " " + state)
