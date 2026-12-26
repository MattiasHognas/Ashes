// tcp-server: accept
// tcp-expect: k6;k5;k4;j4;k3;k2;k1;j1;
// expect: 24
import Ashes.IO
import Ashes.Net.Tcp
import Ashes.Task
import Ashes.Text
let label prefix (i: Int) = prefix + Ashes.Text.fromInt(i) + ";"

let bound sock (i: Int) =
    async(let pending =
        i
        |> label("k")
        |> Ashes.Net.Tcp.send(sock)
    in
        match await pending with
            | Error(_) -> -1
            | Ok(k) -> k)

let raced sock (i: Int) =
    async(match await Ashes.Task.race([i
    |> label("k")
    |> Ashes.Net.Tcp.send(sock)]) with
        | Error(_) -> -1
        | Ok(k) -> k)

let joined sock (i: Int) =
    async(match await Ashes.Task.all([i
    |> label("k")
    |> Ashes.Net.Tcp.send(sock), i
    |> label("j")
    |> Ashes.Net.Tcp.send(sock)]) with
        | Error(_) -> -1
        | Ok(_) -> 6)

let pump sock (n: Int) =
    async(let recursive go (i: Int) (sent: Int) =
        if i <= 0
        then
            match await Ashes.Net.Tcp.close(sock) with
                | Error(_) -> -2
                | Ok(_u) -> sent
        else
            match await (if i % 3 == 0
            then bound(sock)(i)
            else
                if i % 3 == 1
                then joined(sock)(i)
                else raced(sock)(i)) with
                | Error(_) -> -3
                | Ok(k) -> go(i - 1)(sent + k)
    in go(n)(0))

let client (n: Int) =
    async(match await Ashes.Net.Tcp.connect("127.0.0.1")(__TCP_PORT__) with
        | Error(_) -> -1
        | Ok(sock) ->
            match await pump(sock)(n) with
                | Error(_) -> -4
                | Ok(v) -> v)

let run (n: Int) =
    match n
    |> client
    |> Ashes.Task.run with
        | Ok(s) -> Ashes.Text.fromInt(s)
        | Error(e) -> "failed " + e

6
|> run
|> Ashes.IO.print
