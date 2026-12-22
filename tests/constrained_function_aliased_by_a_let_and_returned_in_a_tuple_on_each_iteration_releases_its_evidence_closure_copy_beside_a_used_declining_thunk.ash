// expect: used! 2003000
// A constrained function aliased by a let and returned in an arena tuple on each of 1,000
// iterations: each tuple holds the arena copy of the closure the alias applied, and the counted
// closure is released.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let pairUp x = (x + x, "t")

let keep f = f

let aliased x =
    (let p = pairUp
    in (p, x + x))

let recursive go n acc =
    if n == 0
    then acc
    else
        match aliased(n) with
            | (f, w) ->
                match f(n) with
                    | (v, t) -> go(n - 1)(acc + v + w + Ashes.Text.byteLength(t))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(go(1000)(0)))
