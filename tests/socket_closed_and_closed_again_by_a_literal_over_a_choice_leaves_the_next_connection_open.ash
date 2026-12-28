// expect: closed, refused, hello back
// tcp-server: accept
// tcp-expect: hello
// tcp-send: hello back
// A socket closed by its name and again by a function literal over a name chosen between it and
// another is closed once: the second close answers an error, and the connection that got its number
// stays open.
import Ashes.IO
import Ashes.IO.File
import Ashes.Net.Tcp
import Ashes.Net.Tcp.Server
import Ashes.Task
let ready r =
    match r with
        | Ok(v) -> v
        | Error(message) -> Ashes.IO.panic(message)

let shut (socket: Socket) =
    match (match await Ashes.Net.Tcp.close(socket) with
        | Ok(_) -> "closed"
        | Error(_) -> "refused")
    |> async
    |> Ashes.Task.run with
        | Ok(text) -> text
        | Error(message) -> message

let talk keeps =
    (let first =
        (match await Ashes.Net.Tcp.Server.listen(0) with
            | Ok(socket) -> socket
            | Error(message) -> Ashes.IO.panic(message))
        |> async
        |> Ashes.Task.run
        |> ready
    in
        let other =
            (match await Ashes.Net.Tcp.Server.listen(0) with
                | Ok(socket) -> socket
                | Error(message) -> Ashes.IO.panic(message))
            |> async
            |> Ashes.Task.run
            |> ready
        in
            let chosen =
                if keeps
                then other
                else first
            in
                let once = shut(first)
                in
                    let second =
                        (match await Ashes.Net.Tcp.connect("127.0.0.1")(__TCP_PORT__) with
                            | Ok(socket) -> socket
                            | Error(message) -> Ashes.IO.panic(message))
                        |> async
                        |> Ashes.Task.run
                        |> ready
                    in
                        let again =
                            match [given (u: Int) -> shut(chosen)] with
                                | close :: _ -> close(1)
                                | [] -> "none"
                        in
                            once + ", " + again + ", " + ready((match await Ashes.Net.Tcp.send(second)("hello") with
                                | Error(message) -> message
                                | Ok(_) ->
                                    match await Ashes.Net.Tcp.receive(second)(64) with
                                        | Error(message) -> message
                                        | Ok(text) -> text)
                            |> async
                            |> Ashes.Task.run))

false
|> talk
|> Ashes.IO.print
