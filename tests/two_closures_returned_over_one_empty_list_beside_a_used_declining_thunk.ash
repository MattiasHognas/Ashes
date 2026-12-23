// expect: used! 0 24 48 2400000 0 14 2893
// Two closures returned together over the same local list, which may be empty: the second closure's
// environment takes a reference of its own, and an empty list has no cell to take one of. Over 0, 1,
// 2 and 100,000 rounds, with pairs kept across further allocations. Beside a used declining thunk.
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
        (given (x) -> x + sumLen(names), given (y) -> y + sumLen(names)))

let triple v =
    (let names = churn(v)([])
    in
        (given (x) -> x + sumLen(names), Some(names), given (y) -> y + sumLen(names)))

let show p =
    match p with
        | (f, g) -> f(1) + g(1)

let showTriple p =
    match p with
        | (f, Some(ns), g) -> f(0) + sumLen(ns) + g(0)
        | _ -> 0

let recursive loop n acc =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + show(make(0)) + show(make(3)) + showTriple(triple(0)) + showTriple(triple(4)) + 2)

let keptEmpty = make(0)

let keptFull = make(6)

let rounds =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + rounds + " " + Ashes.Text.fromInt(show(keptEmpty) - 2) + " " + Ashes.Text.fromInt(show(keptFull)) + " " + Ashes.Text.fromInt(sumLen(noise)))
