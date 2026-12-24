// The port field of a socket address has 16 bits. Cut to them, listen(70000) took port 4464 and
// listen(-1) port 65535. Port 0 asks a listener for any free port; nothing can be reached at it.
// expect: listen 70000 Ashes.Net.Tcp.Server.listen() port must be from 0 to 65535|listen -1 Ashes.Net.Tcp.Server.listen() port must be from 0 to 65535|listen 0 Ok|serve 65536 Ashes.Net.Tcp.Server.listen() port must be from 0 to 65535|connect 70000 Ashes.Net.Tcp.connect() port must be from 1 to 65535|connect 0 Ashes.Net.Tcp.connect() port must be from 1 to 65535|connect -65000 Ashes.Net.Tcp.connect() port must be from 1 to 65535|tls 70000 Ashes.Net.Tcp.connect() port must be from 1 to 65535|http 0 Ashes.Net.Tcp.connect() port must be from 1 to 65535|http 70000 malformed URL|https 70000 malformed URL|end
import Ashes.IO
import Ashes.Net.Http
import Ashes.Net.Http.Server
import Ashes.Net.Tcp
import Ashes.Net.Tcp.Server
import Ashes.Net.Tls
import Ashes.Net.Tls.Server
import Ashes.Task
let say name result = Ashes.IO.write(name + " " + result + "|")

let ended t =
    match Ashes.Task.run(t) with
        | Ok(_) -> "Ok"
        | Error(m) -> m

let handler c = Ashes.Net.Tcp.close(c)

let _r1 =
    70000
    |> Ashes.Net.Tcp.Server.listen
    |> ended
    |> say("listen 70000")

let _r2 =
    -1
    |> Ashes.Net.Tcp.Server.listen
    |> ended
    |> say("listen -1")

let _r3 =
    0
    |> Ashes.Net.Tcp.Server.listen
    |> ended
    |> say("listen 0")

let _r4 =
    handler
    |> Ashes.Net.Tcp.Server.serve(65536)
    |> ended
    |> say("serve 65536")

let _r5 =
    70000
    |> Ashes.Net.Tcp.connect("127.0.0.1")
    |> ended
    |> say("connect 70000")

let _r6 =
    0
    |> Ashes.Net.Tcp.connect("127.0.0.1")
    |> ended
    |> say("connect 0")

let _r7 =
    -65000
    |> Ashes.Net.Tcp.connect("127.0.0.1")
    |> ended
    |> say("connect -65000")

let _r8 =
    70000
    |> Ashes.Net.Tls.connect("127.0.0.1")
    |> ended
    |> say("tls 70000")

let _r9 =
    "http://127.0.0.1:0/"
    |> Ashes.Net.Http.get
    |> ended
    |> say("http 0")

let _r10 =
    "http://127.0.0.1:70000/"
    |> Ashes.Net.Http.get
    |> ended
    |> say("http 70000")

let _r11 =
    "https://127.0.0.1:70000/"
    |> Ashes.Net.Http.get
    |> ended
    |> say("https 70000")

Ashes.IO.print("end")
