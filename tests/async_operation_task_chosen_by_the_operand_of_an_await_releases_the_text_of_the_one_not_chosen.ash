// tcp-server: accept
// tcp-expect: t8;c8;x8;y8;o7;b7;y7;t6;a6;x6;o5;c5;y5;t4;b4;x4;y4;o3;a3;y3;t2;c2;x2;o1;a1;y1;
// expect: 78 n5;
import Ashes.IO
import Ashes.Net.Tcp
import Ashes.Task
import Ashes.Text
let label prefix (i: Int) = prefix + Ashes.Text.fromInt(i) + ";"

let chosenByIf sock (i: Int) =
    async(let t =
        i
        |> label("t")
        |> Ashes.Net.Tcp.send(sock)
    in
        let o =
            i
            |> label("o")
            |> Ashes.Net.Tcp.send(sock)
        in
            match await (if i % 2 == 0
            then t
            else o) with
                | Error(_) -> -1
                | Ok(k) -> k)

let chosenByMatch sock (i: Int) =
    async(let a =
        i
        |> label("a")
        |> Ashes.Net.Tcp.send(sock)
    in
        let b =
            i
            |> label("b")
            |> Ashes.Net.Tcp.send(sock)
        in
            match await (match i % 3 with
                | 0 -> a
                | 1 ->
                    if i > 3
                    then b
                    else a
                | _ ->
                    i
                    |> label("c")
                    |> Ashes.Net.Tcp.send(sock)) with
                | Error(_) -> -1
                | Ok(k) -> k)

let chosenThenAwaited sock (i: Int) =
    async(let t =
        i
        |> label("x")
        |> Ashes.Net.Tcp.send(sock)
    in
        let o =
            i
            |> label("y")
            |> Ashes.Net.Tcp.send(sock)
        in
            match await (if i % 2 == 0
            then t
            else o) with
                | Error(_) -> -1
                | Ok(k) ->
                    if i % 4 == 0
                    then
                        match await o with
                            | Error(_) -> -2
                            | Ok(j) -> k + j
                    else k)

let pump sock (n: Int) =
    async(let recursive go (i: Int) (sent: Int) =
        if i <= 0
        then
            match await Ashes.Net.Tcp.close(sock) with
                | Error(_) -> -2
                | Ok(_u) -> sent
        else
            match await chosenByIf(sock)(i) with
                | Error(_) -> -3
                | Ok(k) ->
                    match await chosenByMatch(sock)(i) with
                        | Error(_) -> -4
                        | Ok(m) ->
                            match await chosenThenAwaited(sock)(i) with
                                | Error(_) -> -5
                                | Ok(x) -> go(i - 1)(sent + k + m + x)
    in go(n)(0))

let client (n: Int) =
    async(match await Ashes.Net.Tcp.connect("127.0.0.1")(__TCP_PORT__) with
        | Error(_) -> -1
        | Ok(sock) ->
            match await pump(sock)(n) with
                | Error(_) -> -6
                | Ok(v) -> v)

let run (n: Int) =
    match n
    |> client
    |> Ashes.Task.run with
        | Ok(s) -> Ashes.Text.fromInt(s)
        | Error(e) -> "failed " + e

Ashes.IO.print(run(8) + " " + label("n")(5))
