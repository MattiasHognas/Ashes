// expect: 10 90 45
// The parallel specialization of Parallel.map/mapGrained is called raw, so a list its argument just
// produced (`range(0)(10)`) had no owner; it is released once the call returns, the result keeping
// nothing of a list of integers.
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
let recursive range lo hi =
    if lo >= hi
    then []
    else lo :: range(lo + 1)(hi)

let recursive sum xs =
    match xs with
        | [] -> 0
        | h :: t -> h + sum(t)

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: t -> 1 + count(t)

let strs =
    10
    |> range(0)
    |> Ashes.Task.Parallel.map(given (x) -> Ashes.Text.fromInt(x))

let doubled =
    10
    |> range(0)
    |> Ashes.Task.Parallel.mapGrained(3)(given (x) -> x * 2)

let same =
    10
    |> range(0)
    |> Ashes.Task.Parallel.map(given (x) -> x)

Ashes.IO.print(Ashes.Text.fromInt(count(strs)) + " " + Ashes.Text.fromInt(sum(doubled)) + " " + Ashes.Text.fromInt(sum(same)))
