// expect: used! 4q
// A string stored in the tuple each arm of a match returns: the tuple holds a copy of it, and the
// reference the function entry took to the string is released once the match is done. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let double x = x + x

let run x =
    (let p = [double]
    in
        match p with
            | f :: _ -> (f(1), x)
            | [] -> (0, x))

let twice x =
    x
    |> run
    |> run

let shown =
    match twice("q") with
        | (a, (b, c)) -> Ashes.Text.fromInt(a + b) + c

Ashes.IO.print(usedThunk(0) + " " + shown)
