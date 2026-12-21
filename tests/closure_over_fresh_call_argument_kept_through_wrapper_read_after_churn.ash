// expect: 4512052497 14 657 3840
// Closures over fresh string lists, strings and tuples, built in several call shapes (through a
// wrapper, in either branch of a conditional, used at once, from a fresh tuple, as a list of closures),
// are kept and read after 1,000 further allocations. The call's result escapes, so its fresh
// argument is handed over as an arena copy and the counted original is released before the call.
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

let mk xs =
    Job(given (_u) -> total(0)(xs))

let mkS s =
    Job(given (_u) -> Ashes.Text.byteLength(s) * 1000)

let mkT pair =
    Job(given (_u) ->
        match pair with
            | (xs, s) -> total(0)(xs) + Ashes.Text.byteLength(s) * 100000)

let wrap n =
    []
    |> build(0)(n)
    |> mk

let pick b n =
    if b
    then
        []
        |> build(0)(n)
        |> mk
    else mkS(Ashes.Text.fromInt(n) + "-tail")

let mkL xs =
    [given (_u) -> total(0)(xs), given (_u) -> 7]

let wrapL n =
    []
    |> build(0)(n)
    |> mkL

let recursive runFs acc fs =
    match fs with
        | [] -> acc
        | f :: rest -> runFs(acc * 5 + f(Unit))(rest)

let runOne j =
    match j with
        | Job(f) -> f(Unit)

let recursive jobs i acc =
    if i >= 4
    then acc
    else jobs(i + 1)(wrap(i * 10 + 3) :: pick(i == 2)(i * 7 + 1) :: mkT((build(0)(i + 2)([]), Ashes.Text.fromInt(i * 11))) :: acc)

let recursive runAll acc js =
    match js with
        | [] -> acc
        | j :: rest -> runAll(acc * 3 + runOne(j))(rest)

let recursive runAll2Loop acc xs =
    match xs with
        | [] -> acc
        | fs :: rest ->
            runAll2Loop(runFs(acc)(fs))(rest)

let runAll2 xs = runAll2Loop(0)(xs)

let built = jobs(0)([])

let now =
    []
    |> build(0)(12)
    |> mk
    |> runOne

let fss = [wrapL(3), wrapL(15)]

let noise =
    []
    |> churn(0)
    |> total(0)
in
    Ashes.IO.print(Ashes.Text.fromInt(runAll(0)(built)) + " " + Ashes.Text.fromInt(now) + " " + Ashes.Text.fromInt(runAll2(fss)) + " " + Ashes.Text.fromInt(noise))
