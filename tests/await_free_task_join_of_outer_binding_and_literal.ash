// An await-free task ending in a join of a binding of the enclosing scope and a literal hands
// its result to the reader after the binding's scope released it.
// expect: 7-tail err 1384
import Ashes.IO
import Ashes.Task
import Ashes.Text
let build n = Ashes.Text.fromInt(n) + "-tail"

let byIf n =
    (let text = build(n)
    in
        async(if n > -5
        then text
        else "err"))

let byMatch n =
    (let text = build(n)
    in
        async(match Ok(n) with
            | Ok(k) ->
                if k > 0
                then text
                else "err"
            | Error(_e) -> "err"))

let textOf task =
    match Ashes.Task.run(task) with
        | Ok(t) -> t
        | Error(_e) -> "failed"

let recursive drain i acc =
    if i <= 0
    then acc
    else
        drain(i - 1)(acc + Ashes.Text.length(i
        |> byIf
        |> textOf) + Ashes.Text.length(i
        |> byMatch
        |> textOf))

Ashes.IO.print(textOf(byIf(7)) + " " + textOf(byMatch(0)) + " " + Ashes.Text.fromInt(drain(100)(0)))
