// expect: used! 2002ab7
// A constrained tuple value of a constrained local function returned whole and read at top
// level after 1,000 further allocations: its closure element is an arena copy holding its own
// copy of the captured string.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in p)

let q = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let s = noise(1000)([])

match q with
    | (f, n) ->
        match f(s + n) with
            | (v, t) -> Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(v) + t)
