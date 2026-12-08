// expect: stopped=ok
// Two tasks spawned through a plain helper inside an async body, in a program that provides a
// capability and declares an unused function needing it: each task and its Unit result are released
// once (the coroutine body used to read the enclosing function's slot-keyed facts, one release too many)
import Ashes.IO
import Ashes.Task
capability ProbeCap =
    | probeGet : Unit -> Str

provide ProbeCap =
    | probeGet =
        given (probeU) -> "t"

let probeCapUse : Int -> Str needs {ProbeCap} =
    given (probeN) -> ProbeCap.probeGet(Unit) + Ashes.Text.fromInt(probeN)

let leaf k =
    async(match await Ashes.Task.sleep(0) with
        | Ok(_u) -> k + 1
        | Error(_e) -> -1)

let spawnThrough k =
    k
    |> leaf
    |> Ashes.Task.spawn

let stopped =
    match (let _first = spawnThrough(1)
    in
        let _second = spawnThrough(2)
        in
            match await Ashes.Task.sleep(5) with
                | Ok(_u) -> "ok"
                | Error(_e) -> "err")
    |> async
    |> Ashes.Task.run with
        | Ok(v) -> v
        | Error(_e) -> "err"

Ashes.IO.print("stopped=" + stopped)
