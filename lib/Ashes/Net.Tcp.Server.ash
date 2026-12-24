// Ashes.Net.Tcp.Server — TCP server primitives and the serve combinator.
//
// `listen`, `accept` and `forkWorkers` are compiler intrinsics (registered in BuiltinRegistry); the
// combinators below are library code built on top of them plus Ashes.Net.Tcp.send/receive/close.
// `serve` is parallel by default: it runs one independent reactor per online CPU (a fork-based
// multi-reactor), so an endpoint scales across cores without the program choosing a worker count.
// Each reactor binds the port, then loops accepting connections, spawning the handler on each
// (Ashes.Task.spawn), so a slow handler never blocks the accept loop. The handler owns its
// connection (it should close the socket when done) and runs detached — its result is dropped and its
// failure is isolated to its connection, never stopping the loop. A listener/bind failure ends the
// reactor (Error).
import Ashes.Net.Tcp
import Ashes.Task
// The task that ends as the Result an `async` body computed. That Result is the value the body's task
// succeeds with, so an error in it would come out as `Ok(Error(e))`. A body fails through a child it
// does not join: when its scope ends, the error of the failed child becomes the result of the task.
let endingAs task =
    async(match await task with
        | Ok(Ok(value)) -> value
        | Ok(Error(e)) ->
            let _child =
                await Ashes.Task.fork(Ashes.Task.fromResult(Error(e)))
            in Unit
        | Error(e2) ->
            let _child =
                await Ashes.Task.fork(Ashes.Task.fromResult(Error(e2)))
            in Unit)

let serveOne port handler =
    (let recursive loop listener =
        match await Ashes.Net.Tcp.Server.accept(listener) with
            | Error(e) ->
                if e == "__ashes_server_shutdown"
                then Ok(Unit)
                else Error(e)
            | Ok(client) ->
                let _ =
                    client
                    |> handler
                    |> Ashes.Task.spawn
                in loop(listener)
    in
        match await Ashes.Net.Tcp.Server.listen(port) with
            | Error(e2) -> Error(e2)
            | Ok(listener) -> loop(listener))
    |> async
    |> endingAs

let serveParallel port workers handler =
    (match await Ashes.Net.Tcp.Server.forkWorkers(port)(workers) with
        | Error(e) -> Error(e)
        | Ok(_idx) -> await serveOne(port)(handler))
    |> async
    |> endingAs

let serve port handler = serveParallel(port)(0)(handler)

let serveWithDrainTimeout port drainMs handler =
    (let _set = Ashes.Net.Tcp.Server.setDrainTimeout(drainMs)
    in serveParallel(port)(0)(handler))
