// expect: used! pqr.,qr.,r.
// Beside a used generic thunk that declines the closure gate.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive pick (xs: List(Str)) =
    match xs with
        | [] -> []
        | x :: rest ->
            if x == "skip"
            then pick(rest)
            else
                match pick(rest) with
                    | [] -> [x + "."]
                    | h :: t -> x + h :: h :: t

let kept = pick(["p", "skip", "q", "r"])

kept
|> Ashes.Text.join(",")
|> Ashes.IO.print
