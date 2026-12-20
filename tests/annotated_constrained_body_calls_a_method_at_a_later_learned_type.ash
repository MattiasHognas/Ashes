// expect: s
// An annotated constrained function calls Seed.first once inside Ashes.Text.fromInt and once for
// its declared type parameter; only the second uses the hidden dictionary.
trait Seed(a) =
    | first : Unit -> a

implement Seed(Int) =
    | first =
        given (_unit) -> 7

implement Seed(Str) =
    | first =
        given (_unit) -> "s"

let pick : Unit -> a requires {Seed(a)} =
    given (u) ->
        match (u
        |> Seed.first
        |> Ashes.Text.fromInt, Seed.first(u)) with
            | (_, b) -> b

let text : Str = pick(Unit)

Ashes.IO.print(text)
