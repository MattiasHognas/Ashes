// expect: Ashes TLS handshake failed: X509 - The CRT/CRL/CSR format is invalid, e.g. different type expected
// tcp-server: accept
// The server half of a handshake given a certificate that cannot be read fails before it has a
// connection. The error's text was looked for in that connection, at address zero: a server given a
// wrong certificate file crashed at its first client.
import Ashes.IO
import Ashes.Net.Tcp
import Ashes.Net.Tls.Server
import Ashes.Task
Ashes.IO.print(match (match await Ashes.Net.Tcp.connect("127.0.0.1")(__TCP_PORT__) with
    | Error(message) -> "connect: " + message
    | Ok(socket) ->
        match await Ashes.Net.Tls.Server.handshake(socket)("no certificate")("no key") with
            | Error(message) -> message
            | Ok(_) -> "shaken")
|> async
|> Ashes.Task.run with
    | Ok(text) -> text
    | Error(message) -> message)
