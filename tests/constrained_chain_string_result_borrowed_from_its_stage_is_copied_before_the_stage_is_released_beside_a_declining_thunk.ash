// expect: seed-7|seed-7|no|3840
// A constrained function's closure returns the string it captured, a part of a fresh tuple, asked
// for as an arena copy; the chain copies it into the arena before releasing the handed-over
// stages, and the kept strings are read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

trait Seed(a) =
    | first : Unit -> a

implement Seed(Int) =
    | first =
        given (_unit) -> 7

let firstOf pair =
    match pair with
        | (head, _) -> head

let around label initial =
    given (x) ->
        if x == initial
        then label
        else "no"

let worker pair =
    Unit
    |> Seed.first
    |> around(firstOf(pair))

let ask n = n |> worker(("seed-" + Ashes.Text.fromInt(7), Ashes.Text.fromInt(7000)))

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let kept = worker(("seed-" + Ashes.Text.fromInt(7), Ashes.Text.fromInt(7000)))(7)

let viaHelper = ask(7)

let other = ask(8)

let noise =
    []
    |> churn(0)
    |> total(0)

Ashes.IO.print(kept + "|" + viaHelper + "|" + other + "|" + Ashes.Text.fromInt(noise))
