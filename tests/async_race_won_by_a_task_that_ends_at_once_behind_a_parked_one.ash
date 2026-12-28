// expect: 7,7,7,6,7,107,7
import Ashes.IO
import Ashes.Task
import Ashes.Text
let quick (n: Int) (delayMs: Int) =
    async(if n == 0
    then 7
    else
        match await Ashes.Task.sleep(delayMs) with
            | Error(_e) -> -1
            | Ok(_u) -> n)

let won tasks =
    match tasks
    |> Ashes.Task.race
    |> Ashes.Task.run with
        | Ok(v) -> Ashes.Text.fromInt(v)
        | Error(e) -> "error " + e

let inside (n: Int) =
    match (match await Ashes.Task.race([quick(5)(300), quick(n)(0)]) with
        | Ok(v) -> v + 100
        | Error(_) -> -9)
    |> async
    |> Ashes.Task.run with
        | Ok(v) -> Ashes.Text.fromInt(v)
        | Error(e) -> "error " + e

Ashes.IO.print(won([quick(0)(0), quick(5)(300)]) + "," + won([quick(5)(300), quick(0)(0)]) + "," + won([quick(5)(300), async(7)]) + "," + won([quick(5)(300), quick(6)(1)]) + "," + won([quick(5)(300), quick(6)(1), quick(0)(0)]) + "," + inside(0) + "," + won([quick(4)(300), quick(5)(300), quick(0)(0)]))
