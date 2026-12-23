// tcp-server: accept
// tcp-expect: k4;k3;k2;k1;
// expect: 12
import Ashes.IO
import Ashes.Net.Tcp
import Ashes.Task
import Ashes.Text
let label prefix (i: Int) = prefix + Ashes.Text.fromInt(i) + ";"

let pump sock (n: Int) =
    async(let recursive go (i: Int) (sent: Int) =
        if i <= 0
        then
            match await Ashes.Net.Tcp.close(sock) with
                | Error(_) -> -2
                | Ok(_u) -> sent
        else
            match await Ashes.Net.Tcp.send(sock)(label("k")(i)) with
                | Error(_) -> -3
                | Ok(k) -> go(i - 1)(sent + k)
    in go(n)(0))

let client (n: Int) =
    async(match await Ashes.Net.Tcp.connect("127.0." + Ashes.Text.fromInt(n - n) + ".1")(__TCP_PORT__) with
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

4
|> run
|> Ashes.IO.print
