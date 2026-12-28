// The loser of a race is cancelled, and the memory of its frame goes back to the arena when the arm
// that made it ends. It stayed in the list of waiting tasks, which the end of the run walks to
// release what suspended tasks hold, so the run called a teardown it read out of reclaimed memory
// (a crash in a build with ASHES_ARENA_POISON=1).
// expect: waited
import Ashes.IO
import Ashes.Net.Tcp.Server
import Ashes.Task
let second listener =
    async(match await Ashes.Net.Tcp.Server.accept(listener) with
        | Error(message) -> message
        | Ok(_) -> "a connection nobody made")

let patience _unit =
    async(let _ = await Ashes.Task.sleep(20)
    in "waited")

let run (port: Int) =
    async(match await Ashes.Net.Tcp.Server.listen(port) with
        | Error(message) -> message
        | Ok(listener) ->
            match await Ashes.Task.race([second(listener), patience(Unit)]) with
                | Error(message) -> message
                | Ok(text) -> text)

Ashes.IO.print(match 48750
|> run
|> Ashes.Task.run with
    | Ok(answer) -> answer
    | Error(message) -> message)
