// expect: seed-7|seed-7|no|3840
// A recursive sibling that receives its trait evidence late returns a closure keeping a freshly
// built string; the closure stages the threading caller is handed over are released, and the
// kept strings are read after 1,000 further allocations.
// An unused generic thunk declines closures from counted data.
import Ashes.Text
trait Seed(a) =
    | first : Unit -> a
    | name : a -> Str

implement Seed(Int) =
    | first =
        given (_unit) -> 7
    | name =
        given (value) -> "seed-" + Ashes.Text.fromInt(value)

let around initial =
    (let head = Seed.name(initial)
    in
        given (x) ->
            if x == initial
            then head
            else "no")

let recursive relay u =
    given (x) -> worker(u)(x)
and worker u =
    Unit
    |> Seed.first
    |> around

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

let check = relay(Unit)

let kept = check(7)

let again = check(7)

let other = check(8)

let noise =
    []
    |> churn(0)
    |> total(0)

Ashes.IO.print(kept + "|" + again + "|" + other + "|" + Ashes.Text.fromInt(noise))
