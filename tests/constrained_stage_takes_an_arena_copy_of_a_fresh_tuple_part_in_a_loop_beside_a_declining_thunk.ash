// expect: 8893|seed-3/x
// The same program beside an unused declining helper.
// A constrained function returns a closure keeping a tuple of strings taken out of a fresh tuple,
// once per iteration of a 1,000-iteration loop and once kept past 1,000 further allocations: each
// stage is handed an arena copy and the counted part is released at once.
import Ashes.Collection.List as List
let thunk f x =
    given (_u) -> f(x)

let firstOf pair =
    match pair with
        | (head, _) -> head

let around label initial =
    given (x) ->
        if x == initial
        then label
        else ("no", "no")

let worker u =
    around(firstOf((("seed-" + Ashes.Text.fromInt(u), "x"), 0)))(u)

let width pair =
    match pair with
        | (a, b) -> Ashes.Text.byteLength(a) + Ashes.Text.byteLength(b)

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + width(worker(i)(i)))

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let kept = worker(3)

let noise =
    []
    |> churn(0)
    |> List.length

let shown =
    match kept(3) with
        | (a, b) -> a + "/" + b

Ashes.IO.print(Ashes.Text.fromInt(loop(1000)(0) + noise - 1000) + "|" + shown)
