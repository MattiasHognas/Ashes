// tcp-server: accept
// tcp-expect: POST /echo HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 5\r\nConnection: close\r\n\r\nbody7
// tcp-send: HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nposted
// expect: posted
// The url and the body are views of other texts' bytes, the tails unconsText returns.
import Ashes.IO
import Ashes.Net.Http
import Ashes.Task
import Ashes.Text
let post (url: Str) (body: Str) =
    match await Ashes.Net.Http.post(url)(body)
    |> async
    |> Ashes.Task.run with
        | Ok(Ok(text)) -> text
        | Ok(Error(err)) -> err
        | Error(err) -> err

let run (n: Int) =
    match Ashes.Text.unconsText("xhttp://127.0.0.1:" + Ashes.Text.fromInt(__TCP_PORT__ + n - 7) + "/echo") with
        | None -> "no url"
        | Some((_, url)) ->
            match Ashes.Text.unconsText("xbody" + Ashes.Text.fromInt(n)) with
                | None -> "no body"
                | Some((_, body)) -> post(url)(body)

7
|> run
|> Ashes.IO.print
