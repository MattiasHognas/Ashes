// expect: s42|4000
// A constrained body matches a tuple holding a trait method's result at its type variable and
// returns it; the string instance builds it on the reference-counted heap unless asked, so the
// shared body asks for an arena copy. Read once and in a 1,000-iteration loop.
trait Seed(a) =
    | first : Unit -> a

implement Seed(Int) =
    | first =
        given (_unit) -> 7

implement Seed(Str) =
    | first =
        given (_unit) -> "s" + Ashes.Text.fromInt(42)

let pick u =
    match (u
    |> Seed.first
    |> Ashes.Text.fromInt, Seed.first(u)) with
        | (_, b) -> b

let text : Str = pick(Unit)

let recursive loop i acc =
    if i == 0
    then acc
    else
        let s : Str = pick(Unit)
        in loop(i - 1)(acc + Ashes.Text.byteLength(s) + 1)

Ashes.IO.print(text + "|" + Ashes.Text.fromInt(loop(1000)(0)))
