// expect: 1574 3840
// A let-bound closure that the function only calls inside another closure is captured by that
// closure, which the function returns inside a constructor, beside an unused generic thunk that
// keeps the closure type out of counted data. read after 1,000 further allocations.
import Ashes.Text
import Ashes.IO
type Job =
    | Job(Unit -> Int)

let recursive build i n acc =
    if i >= n
    then acc
    else build(i + 1)(n)(Ashes.Text.fromInt(i) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let thunk f x =
    given (_u) -> f(x)

let mk xs =
    (let inner =
        given (_u) -> total(0)(xs)
    in
        Job(given (_u) -> inner(Unit) + 1))

let runOne j =
    match j with
        | Job(f) -> f(Unit)

let recursive jobs i acc =
    if i >= 4
    then acc
    else
        jobs(i + 1)(mk(build(0)(i * 100 + 10)([])) :: acc)

let recursive runAll acc js =
    match js with
        | [] -> acc
        | j :: rest -> runAll(acc + runOne(j))(rest)

let built = jobs(0)([])

let noise =
    []
    |> churn(0)
    |> total(0)
in
    Ashes.IO.print(Ashes.Text.fromInt(runAll(0)(built)) + " " + Ashes.Text.fromInt(noise))
