// expect: abcabc
// A constrained helper applied at Str is lowered as a primitive operator copy, which returns the
// concatenation on the reference-counted heap unless its caller asks for an arena copy; the loop
// threading the result asks, so no accumulator is left behind.
let concat a b = a + b

let recursive go xs (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest ->
            x
            |> concat(acc)
            |> go(rest)

""
|> go(["a", "b", "c", "a", "b", "c"])
|> Ashes.IO.print
