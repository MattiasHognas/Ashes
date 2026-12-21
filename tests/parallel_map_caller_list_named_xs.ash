// expect: 7638 7648 7658 7668 7678 7688 7698 7708
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
import Ashes.Collection.List
let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let recursive build i n acc =
    if i >= n
    then acc
    else build(i + 1)(n)(Ashes.Text.fromInt(i * 3) :: acc)

let xs = build(0)(2000)([])

let c = total(0)(xs)

let viaMap =
    Ashes.Task.Parallel.map(given (k) -> k * 10 + c)([1, 2, 3, 4, 5, 6, 7, 8])

let recursive show xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> show(rest)(acc + " " + Ashes.Text.fromInt(x))
in
    ""
    |> show(viaMap)
    |> Ashes.Text.trim
    |> Ashes.IO.print
