// expect: used! 0 55 110 5500000 2893 2893 same
// A function returning a closure over a local list beside the list itself, in a tuple or a list: the
// closure's environment took the only reference over and the other part held none, so releasing both
// freed the list twice, and the lists built afterwards shared its cells. Over 0, 1, 2 and 100,000
// rounds, with an empty list among them, followed by further allocations that are read back. Beside a used declining thunk.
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

let recursive same xs ys =
    match (xs, ys) with
        | ([], []) -> "same"
        | (x :: xr, y :: yr) ->
            if x == y
            then same(xr)(yr)
            else "different"
        | _ -> "different"

let after v =
    (let names = churn(v)([])
    in
        (Action(given (x) -> x + sumLen(names) * 5), names))

let before v =
    (let names = churn(v)([])
    in
        (names, given (x) -> x + sumLen(names) * 3))

let twice v =
    (let names = churn(v)([])
    in
        (Action(given (x) -> x + sumLen(names)), [names, names]))

let useAfter p =
    match p with
        | (Action(f), ns) -> f(0) + sumLen(ns)

let useBefore p =
    match p with
        | (ns, f) -> f(0) + sumLen(ns)

let useTwice p =
    match p with
        | (Action(f), ns :: _) -> f(0) * 0 + sumLen(ns)
        | _ -> 0

let recursive loop n acc =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + useAfter(after(5)) + useBefore(before(5)) + useTwice(twice(5)) + useAfter(after(0)))

let rounds =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0))

let first = churn(1000)([])

let second = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + rounds + " " + Ashes.Text.fromInt(sumLen(first)) + " " + Ashes.Text.fromInt(sumLen(second)) + " " + same(first)(second))
