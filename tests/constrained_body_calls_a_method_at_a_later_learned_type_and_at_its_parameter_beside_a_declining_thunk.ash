// expect: 7
// An inferred constrained binding calls Seed.first once where a later argument fixes it at Int
// and once for its own type parameter; the first takes the Seed(Int) instance the discovery pass
// proved, not the hidden dictionary, so the binding keeps its requirement.
import Ashes.Text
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
    |> around(Unit
    |> Seed.first
    |> Ashes.Text.fromInt)

7
|> worker(("seed-" + Ashes.Text.fromInt(7), Ashes.Text.fromInt(7000)))
|> Ashes.IO.print
