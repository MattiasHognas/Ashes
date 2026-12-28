// tcp-server: accept
// tcp-expect: a;pad3;x;bnd3;two3;rec3;hd3;all3;lp3;mk3;lp2;mk2;lp1;mk1;
// expect: 2 5 5 5 5 4 5 24
import Ashes.IO
import Ashes.Net.Tcp
import Ashes.Task
import Ashes.Text
type Note =
    | Note(Str, Int)

let label prefix (i: Int) = prefix + Ashes.Text.fromInt(i) + ";"

let show (i: Int) = " " + Ashes.Text.fromInt(i)

// A task handed out of the scope of the name its text is bound to.
let made sock (i: Int) =
    (let pad = label("mk")(i)
    in Ashes.Net.Tcp.send(sock)(pad))

let pump sock (n: Int) =
    async(let recursive go (i: Int) (sent: Int) (before: Str) =
        if i <= 0
        then
            match await Ashes.Net.Tcp.close(sock) with
                | Error(_) -> "close failed"
                | Ok(_) -> before + show(sent)
        else
            let pad = label("lp")(i)
            in
                match await Ashes.Net.Tcp.send(sock)(pad) with
                    | Error(_) -> "send failed"
                    | Ok(j) ->
                        match await made(sock)(i) with
                            | Error(_) -> "made failed"
                            | Ok(m) -> go(i - 1)(sent + j + m)(before)
    in
        let a =
            match await Ashes.Net.Tcp.send(sock)("a;") with
                | Error(_) -> -1
                | Ok(_) ->
                    let pad = label("pad")(n)
                    in
                        match await Ashes.Net.Tcp.send(sock)(pad) with
                            | Error(_) -> -2
                            | Ok(j) -> j
        in
            let b =
                let pad = label("bnd")(n)
                in
                    let pending = Ashes.Net.Tcp.send(sock)(pad)
                    in
                        let other = label("zzz")(n) + label("yyy")(n) + label("www")(n)
                        in
                            match await Ashes.Net.Tcp.send(sock)("x;") with
                                | Error(_) -> -3
                                | Ok(_) ->
                                    match await pending with
                                        | Error(_) -> -2
                                        | Ok(j) -> j + Ashes.Text.byteLength(other) - 15
            in
                let c =
                    let pad = label("two")(n)
                    in
                        match await Ashes.Net.Tcp.send(sock)(pad) with
                            | Error(_) -> -2
                            | Ok(j) -> j + Ashes.Text.byteLength(pad) - 5
                in
                    let d =
                        let note =
                            Note(label("rec")(n))(n)
                        in
                            match note with
                                | Note(text, _) ->
                                    match await Ashes.Net.Tcp.send(sock)(text) with
                                        | Error(_) -> -2
                                        | Ok(j) -> j
                    in
                        let e =
                            let texts = [label("hd")(n), label("tl")(n)]
                            in
                                match texts with
                                    | [] -> -3
                                    | head :: _ ->
                                        match await Ashes.Net.Tcp.send(sock)(head) with
                                            | Error(_) -> -2
                                            | Ok(j) -> j
                        in
                            let f =
                                let pad = label("all")(n)
                                in
                                    match await Ashes.Task.all([Ashes.Net.Tcp.send(sock)(pad)]) with
                                        | Error(_) -> -2
                                        | Ok(_) -> 5
                            in go(n)(0)(show(a) + show(b) + show(c) + show(d) + show(e) + show(f)))

let client (n: Int) =
    async(let host = "127.0.0." + Ashes.Text.fromInt(1)
    in
        match await Ashes.Net.Tcp.connect(host)(__TCP_PORT__) with
            | Error(_) -> "no connection"
            | Ok(sock) ->
                match await pump(sock)(n) with
                    | Error(_) -> "pump failed"
                    | Ok(text) -> Ashes.Text.fromInt(Ashes.Text.byteLength(host) - 7) + text)

let run (n: Int) =
    match n
    |> client
    |> Ashes.Task.run with
        | Ok(s) -> s
        | Error(e) -> "failed " + e

3
|> run
|> Ashes.IO.print
