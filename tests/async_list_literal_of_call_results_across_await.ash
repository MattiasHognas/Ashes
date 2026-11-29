// A suspending task's list literal of call results, held across an await, keeps its strings
// readable after the await and owns no reference-counted copy of them past the task.
// expect: 7-tail,8-tail,9-tail 2000
import Ashes.IO
import Ashes.Task
import Ashes.Text
import Ashes.Collection.List
let build n = Ashes.Text.fromInt(n) + "-tail"

let listTask n =
    async(let made = [build(n), build(n + 1), build(n + 2)]
    in
        match await Ashes.Task.sleep(0) with
            | Ok(_u) -> Ashes.Text.join(",")(made)
            | Error(_e) -> "err")

let run n =
    match n
    |> listTask
    |> Ashes.Task.run with
        | Ok(v) -> v
        | Error(_e) -> "err"

let recursive drain i acc =
    if i <= 0
    then acc
    else
        drain(i - 1)(acc + Ashes.Text.length(run(7)))

Ashes.IO.print(run(7) + " " + Ashes.Text.fromInt(drain(100)(0)))
