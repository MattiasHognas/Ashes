// tcp-server: accept
// tcp-expect: k9;k8;a8;k7;k6;a6;k5;k4;a4;k3;k2;a2;k1;
// expect: 30 1000 fill999 n5;
import Ashes.IO
import Ashes.Net.Tcp
import Ashes.Task
import Ashes.Text
let label prefix (i: Int) = prefix + Ashes.Text.fromInt(i) + ";"

let recursive fill (i: Int) (acc: List(Str)) =
    if i >= 1000
    then acc
    else fill(i + 1)("fill" + Ashes.Text.fromInt(i) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let first (xs: List(Str)) =
    match xs with
        | [] -> "none"
        | x :: _ -> x

let neverInFunction sock (i: Int) =
    (let unused =
        i
        |> label("f")
        |> Ashes.Net.Tcp.send(sock)
    in i + 1)

let scoped sock (i: Int) =
    (let inner =
        let unused =
            i
            |> label("s")
            |> Ashes.Net.Tcp.send(sock)
        in i * 2
    in
        let kept = label("n")(inner)
        in Ashes.Text.byteLength(kept) + neverInFunction(sock)(i) - i - 1)

let pump sock (n: Int) =
    async(let recursive go (i: Int) (sent: Int) =
        if i <= 0
        then
            match await Ashes.Net.Tcp.close(sock) with
                | Error(_) -> -2
                | Ok(_u) -> sent
        else
            let unused =
                i
                |> label("u")
                |> Ashes.Net.Tcp.send(sock)
            in
                let maybe =
                    i
                    |> label("a")
                    |> Ashes.Net.Tcp.send(sock)
                in
                    match await Ashes.Net.Tcp.send(sock)(label("k")(i)) with
                        | Error(_) -> -3
                        | Ok(k) ->
                            if i % 2 == 0
                            then
                                match await maybe with
                                    | Error(_) -> -4
                                    | Ok(a) -> go(i - 1)(sent + k + a - 3)
                            else go(i - 1)(sent + scoped(sock)(i))
    in go(n)(0))

let client (n: Int) =
    async(match await Ashes.Net.Tcp.connect("127.0.0.1")(__TCP_PORT__) with
        | Error(_) -> -1
        | Ok(sock) ->
            match await pump(sock)(n) with
                | Error(_) -> -5
                | Ok(v) ->
                    let filled = fill(0)([])
                    in v * 10000 + count(filled)(0))

let run (n: Int) =
    match n
    |> client
    |> Ashes.Task.run with
        | Ok(s) -> Ashes.Text.fromInt(s / 10000) + " " + Ashes.Text.fromInt(s % 10000)
        | Error(e) -> "failed " + e

Ashes.IO.print(run(9) + " " + first(fill(0)([])) + " " + label("n")(5))
