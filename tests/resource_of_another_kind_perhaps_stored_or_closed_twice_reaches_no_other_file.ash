// expect: 40 open, 60 closed, 40 open
// skip-on: win-x64
import Ashes.IO
import Ashes.IO.File
import Ashes.IO.Process
import Ashes.Net.Tcp
import Ashes.Net.Tcp.Server
import Ashes.Task
let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let opened (n: Int) =
    match Ashes.IO.File.open("/dev/null") with
        | Ok(file) -> file
        | Error(message) -> Ashes.IO.panic(message)

let spawned (n: Int) =
    match Ashes.IO.Process.spawn("/bin/echo")(["one"]) with
        | Ok(process) -> process
        | Error(message) -> Ashes.IO.panic(message)

let said pair =
    match pair with
        | (process, _) ->
            match Ashes.IO.Process.readStdoutLine(process) with
                | Some(_) -> 1
                | None -> 0

// The files opened behind the end of the first process get its numbers.
let processes n =
    (let third =
        let first = spawned(n)
        in
            let second = spawned(n)
            in
                let chosen =
                    if n % 2 == 0
                    then first
                    else second
                in
                    let pair = (first, 1)
                    in
                        let heard =
                            let other = (chosen, 1)
                            in said(other)
                        in
                            let file =
                                let filler = opened(heard)
                                in
                                    filler
                                    |> state
                                    |> opened
                            in
                                let last = said(pair)
                                in
                                    if last + heard == 1 + n % 2
                                    then file
                                    else Ashes.IO.panic("both said it")
    in state(third))

let sockets n =
    async(
        match await Ashes.Net.Tcp.Server.listen(0) with
            | Error(message) -> (0, 0)
            | Ok(first) ->
                match await Ashes.Net.Tcp.Server.listen(0) with
                    | Error(message) -> (0, 0)
                    | Ok(second) ->
                        let chosen =
                            if n % 2 == 0
                            then first
                            else second
                        in
                            let one =
                                match await Ashes.Net.Tcp.close(first) with
                                    | Ok(_) -> 1
                                    | Error(_) -> 0
                            in
                                let third = opened(n)
                                in
                                    let two =
                                        match await Ashes.Net.Tcp.close(chosen) with
                                            | Ok(_) -> 1
                                            | Error(_) -> 0
                                    in (state(third), one + two)
    )

let recursive rounds n a b c =
    if n == 0
    then Ashes.Text.fromInt(a) + " open, " + Ashes.Text.fromInt(b) + " closed, " + Ashes.Text.fromInt(c) + " open"
    else
        match n
        |> sockets
        |> Ashes.Task.run with
            | Error(message) -> message
            | Ok((open_, closed)) -> rounds(n - 1)(a + open_)(b + closed)(c + processes(n))

0
|> rounds(40)(0)(0)
|> Ashes.IO.print
