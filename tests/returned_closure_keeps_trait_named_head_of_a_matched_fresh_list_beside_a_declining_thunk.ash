// expect: seed-7|seed-7|no|3840
// A function binds a freshly built list whose head comes from a trait method, matches it in place
// and returns a closure keeping the head that it compares through a trait-constrained `==`; the
// list is released when the match ends, and the kept string is read after 1,000 further allocations.
// An unused generic thunk declines closures from counted data.
import Ashes.Text
trait Seed(a) =
    | name : a -> Str

implement Seed(Int) =
    | name =
        given (value) -> "seed-" + Ashes.Text.fromInt(value)

let around initial =
    (let names = [Seed.name(initial), Ashes.Text.fromInt(1000)]
    in
        match names with
            | head :: _ ->
                given (x) ->
                    if x == initial
                    then head
                    else "no"
            | [] ->
                given (_x) -> "empty")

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

let check = around(7)

let noise =
    []
    |> churn(0)
    |> total(0)

let kept = check(7)

let again = check(7)

let other = check(8)

Ashes.IO.print(kept + "|" + again + "|" + other + "|" + Ashes.Text.fromInt(noise))
