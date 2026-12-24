// A file, a process or a socket a detached task captured moves into it and is closed there, once; the
// record around the socket and the text beside it are the task's own as well.
// file: detached_input.txt = first line
// expect: made1 first line|Ok opened500|made2 child3|Ok started500|closed made3|Ok made3 got hello500|greeted|Ok welcome made4|end
import Ashes.IO
import Ashes.IO.File
import Ashes.IO.Process
import Ashes.Net.Tcp
import Ashes.Net.Tcp.Server
import Ashes.Task
import Ashes.Text
type Conn =
    | socket: Socket
    | peer: Str

let say text = Ashes.IO.write(text + "|")

let recursive fill n acc =
    if n == 0
    then acc
    else fill(n - 1)("noise" + Ashes.Text.fromInt(n) :: acc)

let recursive size xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> size(rest)(acc + 1)

let make k = "made" + Ashes.Text.fromInt(k)

let run t =
    say(match Ashes.Task.run(t) with
        | Ok(v) -> "Ok " + v
        | Error(m) -> "Error " + m)

let ofFile ms file name =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) ->
            match Ashes.IO.File.readLine(file) with
                | None -> say("no line " + name)
                | Some(line) -> say(name + " " + line))

let spawnFile n =
    match Ashes.IO.File.open("detached_input.txt") with
        | Error(m) -> m
        | Ok(file) ->
            let _u =
                n
                |> make
                |> ofFile(5)(file)
                |> Ashes.Task.spawn
            in "opened"

let _r1 =
    (let r = spawnFile(1)
    in
        let noise =
            size(fill(500)([]))(0)
        in
            match await Ashes.Task.sleep(50) with
                | Error(m) -> m
                | Ok(_) -> r + Ashes.Text.fromInt(noise))
    |> async
    |> run

let ofProcess ms child name =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) ->
            match Ashes.IO.Process.readStdoutLine(child) with
                | None -> say("no output " + name)
                | Some(line) ->
                    say(name + " " + line + Ashes.Text.fromInt(Ashes.IO.Process.waitForExit(child))))

let spawnProcess n =
    match Ashes.IO.Process.spawn("/bin/sh")(["-c", "echo child; exit 3"]) with
        | Error(m) -> m
        | Ok(child) ->
            let _u =
                n
                |> make
                |> ofProcess(5)(child)
                |> Ashes.Task.spawn
            in "started"

let _r2 =
    (let r = spawnProcess(2)
    in
        let noise =
            size(fill(500)([]))(0)
        in
            match await Ashes.Task.sleep(50) with
                | Error(m) -> m
                | Ok(_) -> r + Ashes.Text.fromInt(noise))
    |> async
    |> run

let answer conn =
    async(match await Ashes.Net.Tcp.receive(conn.socket)(100) with
        | Error(m) -> say("receive " + m)
        | Ok(text) ->
            match await Ashes.Net.Tcp.send(conn.socket)(conn.peer + " got " + text) with
                | Error(m) -> say("send " + m)
                | Ok(_) ->
                    match await Ashes.Net.Tcp.close(conn.socket) with
                        | Error(m) -> say("close " + m)
                        | Ok(_) -> say("closed " + conn.peer))

let plain client greeting =
    async(match await Ashes.Task.sleep(3) with
        | Error(_) -> Unit
        | Ok(_) ->
            match await Ashes.Net.Tcp.send(client)(greeting) with
                | Error(m) -> say("send " + m)
                | Ok(_) -> say("greeted"))

let talk port text =
    async(match await Ashes.Net.Tcp.connect("127.0.0.1")(port) with
        | Error(m) -> m
        | Ok(sock) ->
            match await Ashes.Net.Tcp.send(sock)(text) with
                | Error(m) -> m
                | Ok(_) ->
                    match await Ashes.Net.Tcp.receive(sock)(100) with
                        | Error(m) -> m
                        | Ok(reply) -> reply)

let port = 21733

let _r3 =
    (match await Ashes.Net.Tcp.Server.listen(port) with
        | Error(m) -> m
        | Ok(listener) ->
            match await Ashes.Task.fork(talk(port)("hello")) with
                | Error(_) -> "fork"
                | Ok(first) ->
                    match await Ashes.Net.Tcp.Server.accept(listener) with
                        | Error(m) -> m
                        | Ok(client) ->
                            let _u =
                                Conn(socket = client, peer = make(3))
                                |> answer
                                |> Ashes.Task.spawn
                            in
                                let noise =
                                    size(fill(500)([]))(0)
                                in
                                    match await Ashes.Task.join(first) with
                                        | Error(m) -> m
                                        | Ok(reply) ->
                                            match await Ashes.Task.sleep(20) with
                                                | Error(m) -> m
                                                | Ok(_) -> reply + Ashes.Text.fromInt(noise))
    |> async
    |> run

let _r4 =
    (match await Ashes.Net.Tcp.Server.listen(port + 1) with
        | Error(m) -> m
        | Ok(listener) ->
            match await Ashes.Task.fork(talk(port + 1)("hello")) with
                | Error(_) -> "fork"
                | Ok(first) ->
                    match await Ashes.Net.Tcp.Server.accept(listener) with
                        | Error(m) -> m
                        | Ok(client) ->
                            let _u =
                                "welcome " + make(4)
                                |> plain(client)
                                |> Ashes.Task.spawn
                            in
                                match await Ashes.Task.join(first) with
                                    | Error(m) -> m
                                    | Ok(reply) ->
                                        match await Ashes.Task.sleep(20) with
                                            | Error(m) -> m
                                            | Ok(_) -> reply)
    |> async
    |> run

Ashes.IO.print("end")
