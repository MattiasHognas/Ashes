// tcp-server: hold
// expect: ended,ended,ended
import Ashes.IO
import Ashes.Net.Tcp
import Ashes.Task
import Ashes.Text
let recursive grown (s: Str) (n: Int) =
    if n == 0
    then s
    else grown(s + s)(n - 1)

let big (seed: Int) = grown("x" + Ashes.Text.fromInt(seed))(24)

let napped (ms: Int) =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> -5
        | Ok(_u) -> -7)

let sending sock (seed: Int) =
    async(let text = big(seed)
    in
        match await Ashes.Net.Tcp.send(sock)(text) with
            | Error(_) -> -3
            | Ok(k) -> k)

let direct sock (seed: Int) =
    async(let text = big(seed)
    in
        match await Ashes.Task.race([text |> Ashes.Net.Tcp.send(sock), napped(100)]) with
            | Error(_) -> -4
            | Ok(v) -> v)

let wrapped sock (seed: Int) =
    async(match await Ashes.Task.race([sending(sock)(seed), napped(100)]) with
        | Error(_) -> -4
        | Ok(v) -> v)

// A send the peer never reads stays pending where the socket buffers are bounded, and the nap then
// cancels it, which closes the socket; where the system takes the whole text at once it completes.
let shown task =
    match Ashes.Task.run(task) with
        | Ok(v) ->
            if v == -7 || v == -3 || v == -4 || v == 33554432
            then "ended"
            else Ashes.Text.fromInt(v)
        | Error(e) -> "failed " + e

let all sock =
    shown(direct(sock)(1)) + "," + shown(wrapped(sock)(2)) + "," + shown(direct(sock)(3))

Ashes.IO.print(match __TCP_PORT__
|> Ashes.Net.Tcp.connect("127.0.0.1")
|> Ashes.Task.run with
    | Error(e) -> "no connection " + e
    | Ok(sock) -> all(sock))
