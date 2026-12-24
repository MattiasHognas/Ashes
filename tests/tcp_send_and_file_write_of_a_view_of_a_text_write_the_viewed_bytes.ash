// tcp-server: accept
// tcp-expect: iew3;iew2;iew1;
// expect: 15 tail7;
import Ashes.IO
import Ashes.IO.File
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
            let pad = label("view")(i)
            in
                match Ashes.Text.unconsText(pad) with
                    | None -> -6
                    | Some((_, rest)) ->
                        match await Ashes.Net.Tcp.send(sock)(rest) with
                            | Error(_) -> -3
                            | Ok(k) -> go(i - 1)(sent + k)
    in go(n)(0))

let client (n: Int) =
    async(match await Ashes.Net.Tcp.connect("127.0.0.1")(__TCP_PORT__) with
        | Error(_) -> -1
        | Ok(sock) ->
            match await pump(sock)(n) with
                | Error(_) -> -5
                | Ok(v) -> v)

let run (n: Int) =
    match n
    |> client
    |> Ashes.Task.run with
        | Ok(s) -> Ashes.Text.fromInt(s)
        | Error(e) -> "failed " + e

let written (i: Int) =
    match i
    |> label("xtail")
    |> Ashes.Text.unconsText with
        | None -> "none"
        | Some((_, rest)) ->
            match Ashes.IO.File.writeText("view_out.txt")(rest) with
                | Error(msg) -> msg
                | Ok(_) ->
                    match Ashes.IO.File.readText("view_out.txt") with
                        | Ok(text) -> text
                        | Error(msg) -> msg

Ashes.IO.print(run(3) + " " + written(7))
