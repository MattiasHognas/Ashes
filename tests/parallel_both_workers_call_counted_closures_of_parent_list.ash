// expect: 416760 417560 140
// Both thunks call every closure of a list the parent built: each closure owns its captured string
// list (closures of type Int -> Int are admitted to counted data), so the list cells, the closures
// and their captures are counted cells of the parent. The worker only borrows them; the parent
// releases the whole list right after the join, twenty times over, and allocates in between.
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

let mk xs =
    given (k) -> k + total(0)(xs)

let recursive adders i acc =
    if i >= 4
    then acc
    else
        adders(i + 1)(mk(build(0)(i * 1000 + 10)([])) :: acc)

let recursive applyAll k acc fs =
    match fs with
        | [] -> acc
        | f :: rest -> applyAll(k)(acc + f(k))(rest)

let round k =
    (let fs = adders(0)([])
    in
        match Ashes.Task.Parallel.both(given (_u) -> applyAll(k)(0)(fs))(given (_u) -> applyAll(k + 10)(0)(fs)) with
            | (a, b) -> (a, b))

let recursive rounds i acc =
    if i >= 20
    then acc
    else
        match round(i) with
            | (a, b) ->
                match acc with
                    | (x, y, n) ->
                        rounds(i + 1)((x + a, y + b, n + Ashes.Text.byteLength([]
                        |> build(0)(1000)
                        |> total(0)
                        |> Ashes.Text.fromInt) + 3))
in
    match rounds(0)((0, 0, 0)) with
        | (x, y, n) -> Ashes.IO.print(Ashes.Text.fromInt(x) + " " + Ashes.Text.fromInt(y) + " " + Ashes.Text.fromInt(n))
