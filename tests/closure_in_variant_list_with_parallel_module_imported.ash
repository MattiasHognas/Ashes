// expect: 1570 3840
// A list of closures in data, built in a loop that hands each a freshly built string list, is
// read after 1,000 further allocations. Importing Ashes.Task.Parallel declines Unit -> Int for
// counted data (its thunks are generic), so the closures and their holders stay in the arena.
import Ashes.Text
import Ashes.IO
import Ashes.Task.Parallel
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

let mk xs =
    Job(given (_u) -> total(0)(xs))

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
