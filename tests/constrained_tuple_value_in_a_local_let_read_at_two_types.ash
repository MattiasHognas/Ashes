// expect: 6 aab
// A local tuple generalized over Add, read as a scrutinee at Int and at Str inside a function
let double x = x + x

let run unit =
    (let pair = (double, 1)
    in
        let atInt =
            match pair with
                | (f, n) -> f(n + 2)
        in
            match pair with
                | (g, _) -> Ashes.Text.fromInt(atInt) + " " + g("a") + "b")

Unit
|> run
|> Ashes.IO.print
