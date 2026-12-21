// expect: seed-7|seed-7|no|3840
// A recursive sibling that receives its trait evidence late returns a closure keeping a string
// taken from a freshly built tuple, which is released right after the call; the closure stages
// the threading caller is handed over are released, and the kept strings are read after 1,000
// further allocations.
// An unused generic thunk declines closures from counted data.
import Ashes.Text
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

let recursive relay pair =
    given (x) -> worker(pair)(x)
and worker pair =
    Unit
    |> Seed.first
    |> around(firstOf(pair))

let thunk f x =
    given (_u) -> f(x)

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let build n = relay(("seed-" + Ashes.Text.fromInt(n), Ashes.Text.fromInt(n * 1000)))

let check = build(7)

let kept = check(7)

let again = check(7)

let other = check(8)

let noise =
    []
    |> churn(0)
    |> total(0)

Ashes.IO.print(kept + "|" + again + "|" + other + "|" + Ashes.Text.fromInt(noise))
