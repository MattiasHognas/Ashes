// expect: used! 8a7! 14b! xb! 4p- 6n 0 8 16 800000
// A function's returned closure applied where the function is called (`through(xs)(3)`), with a tuple
// of a scalar and a string for result: the closure builds the tuple on the counted
// heap, and the call took it as an arena value without asking for one, so the tuple and its string
// were never released. The call asks for an arena tuple. Read as a scrutinee, stored, kept past
// 1,000 further allocations, through a branch and in 0, 1, 2 and 100,000 rounds. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let through (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                given (y) ->
                    match p with
                        | (f, n) -> f(y + n))

let choose (c: Bool) (tag: Str) =
    (let own = tag + "-"
    in
        given (n: Int) ->
            if c
            then (n + n, own)
            else (n, "n"))

let kept = through(["b"])(6)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match (through([Ashes.Text.fromInt(n % 10)])(1), choose(n % 2 == 0)("t")(1)) with
            | ((a, s), (b, t)) -> loop(n - 1)(acc + a + Ashes.Text.byteLength(s) + b - b + Ashes.Text.byteLength(t) - Ashes.Text.byteLength(t) + 2)

let s = noise(1000)([])

match (through(["a" + Ashes.Text.fromInt(7)])(s - 997), kept) with
    | ((v, t), (w, u)) ->
        match (choose(true)("p")(2), choose(false)("q")(6)) with
            | ((x, a), (y, b)) ->
                Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(v) + t + " " + Ashes.Text.fromInt(w) + u + " x" + u + " " + Ashes.Text.fromInt(x) + a + " " + Ashes.Text.fromInt(y) + b + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)))
