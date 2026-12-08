// expect: 3
// The coroutine numbers its slots from zero, so a slot of the enclosing program holding a known
// function (here a Parallel helper) must not name the function the coroutine keeps in that slot.
import Ashes.Task.Parallel
let counts =
    Ashes.Task.Parallel.map(given (seed: Int) -> seed * 2)([1, 2, 3])

let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

match (let s = await Ashes.Task.sleep(0)
in
    0
    |> len(counts)
    |> Ashes.Text.fromInt
    |> Ashes.IO.print)
|> async
|> Ashes.Task.run with
    | Ok(_) -> Unit
    | Error(_) -> Unit
