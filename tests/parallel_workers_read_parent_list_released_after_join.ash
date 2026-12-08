// expect: 0
// Queue workers and both thunks read a string list the parent built inside a function; the
// parent's only other reference is released as soon as the call returns, and the next round
// allocates over the freed cells. The workers only borrow the list's cells.
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
let recursive build i n acc =
    if i >= n
    then acc
    else build(i + 1)(n)(Ashes.Text.fromInt(i * 3) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let round n =
    (let xs = build(0)(n)([])
    in
        let viaQueue =
            Ashes.Task.Parallel.reduce(given (p) ->
                given (q) -> p + q)(0)(given (k) -> k + total(0)(xs))([1, 2, 3, 4, 5, 6, 7, 8])
        in
            match Ashes.Task.Parallel.both(given (_u) -> total(0)(xs))(given (_u) -> total(0)(xs) * 2) with
                | (a, b) -> viaQueue - 8 * a - 36 + a * 2 - b)

let recursive rounds i acc =
    if i >= 30
    then acc
    else rounds(i + 1)(acc + round(2000 + i * 100))
in
    0
    |> rounds(0)
    |> Ashes.Text.fromInt
    |> Ashes.IO.print
