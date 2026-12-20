// expect: s42,t|2|3000
// A constrained body returns the result of a trait method at its type variable; the list instance
// builds it on the reference-counted heap unless asked, so the shared body asks for an arena copy.
// Read at top level, through a tuple and in a 1,000-iteration loop, after 1,000 further allocations.
import Ashes.Collection.List as List
trait Seed(a) =
    | first : Unit -> a

implement Seed(Int) =
    | first =
        given (_unit) -> 7

implement Seed(List(Str)) =
    | first =
        given (_unit) -> ["s" + Ashes.Text.fromInt(42), "t"]

let pick u =
    match (u
    |> Seed.first
    |> Ashes.Text.fromInt, Seed.first(u)) with
        | (_, b) -> b

let both u =
    (let x = Seed.first(u)
    in (x, x))

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let kept : List(Str) = pick(Unit)

let pair : (List(Str), List(Str)) = both(Unit)

let recursive loop i acc =
    if i == 0
    then acc
    else
        let xs : List(Str) = pick(Unit)
        in loop(i - 1)(acc + List.length(xs))

let noise =
    []
    |> churn(0)
    |> List.length

let joined =
    match kept with
        | a :: b :: _ -> a + "," + b
        | _ -> "bad"

let second =
    match pair with
        | (_, b) -> List.length(b)

Ashes.IO.print(joined + "|" + Ashes.Text.fromInt(second) + "|" + Ashes.Text.fromInt(loop(1000)(0) + noise))
