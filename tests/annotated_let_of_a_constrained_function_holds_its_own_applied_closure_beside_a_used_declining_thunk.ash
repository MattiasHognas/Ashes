// expect: used! 40ab! 12t7 10t7 1000 100000
// `let h : Int -> (Int, Str) = pairUp` with pairUp a local trait-constrained function capturing a
// function-local string: h is pairUp applied to its evidence, a counted closure holding its own
// reference to the string, so the string is released with its let. h returned, captured by a
// returned closure and passed on, each called after further allocations, and made in a loop.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show (r: (Int, Str)) =
    match r with
        | (v, t) -> Ashes.Text.fromInt(v) + t

let keep (g: Int -> (Int, Str)) = g

let returned (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let h : Int -> (Int, Str) = pairUp
            in h)

let wrapped (n: Int) =
    (let tag = "t" + Ashes.Text.fromInt(n)
    in
        let pairUp x = (x + x, tag)
        in
            let h : Int -> (Int, Str) = pairUp
            in
                let wrap (y: Int) = h(y + 1)
                in wrap)

let passed (n: Int) =
    (let tag = "t" + Ashes.Text.fromInt(n)
    in
        let pairUp x = (x + x, tag)
        in
            let h : Int -> (Int, Str) = pairUp
            in keep(h))

let recursive loop i acc =
    if i == 0
    then acc
    else
        match passed(i)(1) with
            | (v, _) -> loop(i - 1)(acc + v - 1)

let r = returned(["a" + "b", "cd"])

let w = wrapped(7)

let p = passed(7)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + show(r(20)) + " " + show(w(5)) + " " + show(p(5)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(loop(100000)(0)))
