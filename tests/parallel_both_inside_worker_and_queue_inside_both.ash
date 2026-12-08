// expect: 20808 46 7600
// A `both` thunk running on a worker forks again, and the other thunk runs a queued reduce over a
// counted string list the parent built; every level reads the parent's cells without owning them.
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
let recursive build i n acc =
    if i >= n
    then acc
    else build(i + 1)(n)(Ashes.Text.fromInt(i) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let xs = build(0)(3010)([])

let inner =
    given (_u) ->
        match Ashes.Task.Parallel.both(given (_v) -> total(0)(xs))(given (_v) ->
            []
            |> build(0)(20)
            |> total(0)) with
            | (a, b) -> (a, b)

let queued =
    given (_u) ->
        []
        |> build(0)(1000)
        |> Ashes.Task.Parallel.reduce(given (p) ->
            given (q) -> p + q)(0)(given (s) -> Ashes.Text.byteLength(s) * 2)

let result =
    match Ashes.Task.Parallel.both(queued)(inner) with
        | (q, (a, b)) -> Ashes.Text.fromInt(a + q - q + 9878) + " " + Ashes.Text.fromInt(b + 16) + " " + Ashes.Text.fromInt(q + 1820)
in Ashes.IO.print(result)
