// expect: 0 | 7638 7648 7658 7668 7678 7688 7698 7708 | 7638 7648 | 7638 7648 7658 | 7638 7648 7658 7668 7678 7688 7698 7708 7718 | 50500 | 6 7 8 9 | 4 5 6 7 | 7638 7648 7658 7668 | 7638 7648 7658 7668 | 7638 7648 7658 7668 | 360 360
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let recursive build i n acc =
    if i >= n
    then acc
    else build(i + 1)(n)(Ashes.Text.fromInt(i * 3) :: acc)

let recursive range i n =
    if i > n
    then []
    else i :: range(i + 1)(n)

let recursive show xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> show(rest)(acc + " " + Ashes.Text.fromInt(x))

let recursive sum xs =
    match xs with
        | [] -> 0
        | x :: rest -> x + sum(rest)

let xs = build(0)(2000)([])

let c = total(0)(xs)

let f =
    given (k) -> k * 10 + c

let combine =
    given (a) ->
        given (b) -> a + b

let label = "n" + Ashes.Text.fromInt(c)

let tags = build(0)(3)([])

let base = 7628

let plain =
    show(Ashes.Task.Parallel.map(f)([1, 2, 3, 4, 5, 6, 7, 8]))("")

let two =
    show(Ashes.Task.Parallel.map(f)([1, 2]))("")

let three =
    show(Ashes.Task.Parallel.map(f)([1, 2, 3]))("")

let nine =
    show(9
    |> range(1)
    |> Ashes.Task.Parallel.map(f))("")

let hundred =
    sum(100
    |> range(1)
    |> Ashes.Task.Parallel.map(f)) - 100 * c

let strCapture =
    Ashes.Task.Parallel.map(given (k) -> Ashes.Text.byteLength(label) + k)([1, 2, 3, 4])

let listCapture =
    Ashes.Task.Parallel.map(given (k) -> total(k)(tags))([1, 2, 3, 4])

let workers1 =
    show(Ashes.Task.Parallel.mapWithWorkers(1)(f)([1, 2, 3, 4]))("")

let workers2 =
    show(Ashes.Task.Parallel.mapWithWorkers(2)(f)([1, 2, 3, 4]))("")

let workers4 =
    show(Ashes.Task.Parallel.mapWithWorkers(4)(f)([1, 2, 3, 4]))("")

let reduced = Ashes.Task.Parallel.reduce(combine)(0)(f)([1, 2, 3, 4, 5, 6, 7, 8]) - 8 * c

let reducedGrained = Ashes.Task.Parallel.reduceGrained(2)(combine)(0)(f)([1, 2, 3, 4, 5, 6, 7, 8]) - 8 * c
in Ashes.IO.print(Ashes.Text.fromInt(c - base) + " |" + plain + " |" + two + " |" + three + " |" + nine + " | " + Ashes.Text.fromInt(hundred) + " |" + show(strCapture)("") + " |" + show(listCapture)("") + " |" + workers1 + " |" + workers2 + " |" + workers4 + " | " + Ashes.Text.fromInt(reduced) + " " + Ashes.Text.fromInt(reducedGrained))
