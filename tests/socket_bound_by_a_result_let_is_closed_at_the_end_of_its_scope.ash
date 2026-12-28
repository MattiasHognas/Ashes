// tcp-server: accept
// tcp-send: hello
// file: let_socket_probe.txt = x
// expect: hello closed
// A socket bound by `let?` is closed at the end of the `let?` body, as the match it abbreviates
// closes it. The descriptor it had is the lowest one, so a file opened afterwards gets it only when
// the socket was closed.
let receiveOnce port =
    (let? sock = await Ashes.Net.Tcp.connect("127.0.0.1")(port)
    in await Ashes.Net.Tcp.receive(sock)(64))

let text =
    match receiveOnce(__TCP_PORT__) with
        | Ok(received) -> received
        | Error(e) -> e

let state =
    match Ashes.IO.File.open("let_socket_probe.txt") with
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
