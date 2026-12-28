// expect: used! 0 1254 2508 125400000 5 3 36 1 2893
// A match on a function's counted result that binds a closure out of it and returns another part,
// the closure itself, or neither: the result is released after its last use, and the closure with
// it, so nothing may read the closure behind that. Over 0, 1, 2 and 100,000 rounds, with results
// kept across further allocations. Beside a used declining thunk.
type Action =
    | Action(Int -> Int)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let make v =
    (let names = churn(v)([])
    in
        (Action(given (x) -> x + sumLen(names) * 10), names))

let part v =
    match make(v) with
        | (Action(f), ns) -> ns

let partOr c v =
    match make(v) with
        | (Action(f), ns) ->
            if c > 0
            then ns
            else []

let run v =
    match make(v) with
        | (Action(f), ns) -> f

let applied v =
    match make(v) with
        | (Action(f), ns) -> f(1) + sumLen(ns)

let named v =
    (let pair = make(v)
    in
        match pair with
            | (Action(f), ns) -> "k" :: ns)

let recursive loop n acc =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + sumLen(part(5)) + sumLen(partOr(1)(3)) + sumLen(partOr(0)(4)) + run(2)(6) + applied(4) + sumLen(named(4)) + 1170)

let kept = part(5)

let keptOr = partOr(1)(3)

let keptRun = run(3)

let keptEmpty = named(0)

let rounds =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + rounds + " " + Ashes.Text.fromInt(sumLen(kept)) + " " + Ashes.Text.fromInt(sumLen(keptOr)) + " " + Ashes.Text.fromInt(keptRun(6)) + " " + Ashes.Text.fromInt(sumLen(keptEmpty)) + " " + Ashes.Text.fromInt(sumLen(noise)))
