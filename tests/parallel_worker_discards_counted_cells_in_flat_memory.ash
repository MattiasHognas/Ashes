// expect: 488890
// Each worker builds and drops 100,000 counted string cells per round; the rounds run one after
// another, so memory stays at one round's worth no matter how many rounds run.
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

let work k =
    total(0)(build(0)(100000)([])) + k - k

let recursive rounds i last =
    if i >= 40
    then last
    else
        match Ashes.Task.Parallel.both(given (_u) -> work(i))(given (_u) -> work(i + 1)) with
            | (a, b) -> rounds(i + 1)(a + b - b)
in
    0
    |> rounds(0)
    |> Ashes.Text.fromInt
    |> Ashes.IO.print
