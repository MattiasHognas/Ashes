// expect: used! 56 4 1 51 | 9 6 41 | 56 4 | 1000 0,18,50,538038 33333
// A function returns a constructor holding a closure and the list it was built from, in a pair: in
// one arm the closure reads the list, in another it captures nothing, or only a number. The first
// pair was counted and the other stayed in the arena, so the caller released neither, and the list
// taken over by one arm's closure was released on none of the other arms. The reading arm first and
// last, in an `if`, in a match of three arms and nested in a second pair, for zero, one, two and
// many iterations, with the pairs kept in a list by a loop and read after a thousand allocations.
// Beside a used declining thunk.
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

let first v =
    (let names = churn(v)([])
    in
        if v > 4
        then
            (Action(given (x) -> x + sumLen(names) * 10), names)
        else
            (Action(given (x) -> x), names))

let last v =
    (let names = churn(v)([])
    in
        if v < 2
        then
            (Action(given (x) -> x), names)
        else
            (Action(given (x) -> x + sumLen(names) * 10), names))

let three v =
    (let names = churn(v)([])
    in
        match v % 3 with
            | 0 ->
                (Action(given (x) -> x + v), names)
            | 1 ->
                (Action(given (x) -> x + sumLen(names) * 10), names)
            | _ ->
                (Action(given (x) -> x), names))

let nested v =
    (let names = churn(v)([])
    in
        if v > 4
        then
            ((Action(given (x) -> x + sumLen(names) * 10), names), v)
        else
            ((Action(given (x) -> x), names), v))

let show p =
    match p with
        | (Action(f), ns) -> f(1) + sumLen(ns)

let showNested q =
    match q with
        | (p, _) -> show(p)

let recursive loop i acc =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + show(first(i % 7)) + show(last(i % 3)) + show(three(i % 5)) + showNested(nested(i % 6)))

let recursive keep i acc =
    if i <= 0
    then acc
    else keep(i - 1)(first(i % 7) :: three(i % 5) :: acc)

let recursive showAll ps acc =
    match ps with
        | [] -> acc
        | p :: rest -> showAll(rest)(acc + show(p))

let a = first(5)

let b = first(3)

let c = last(0)

let d = last(5)

let e = three(3)

let f = three(5)

let g = three(4)

let many = keep(1000)([])

let noise = churn(1000)([])

let text n = Ashes.Text.fromInt(n)

Ashes.IO.print(usedThunk(0) + " " + text(show(a)) + " " + text(show(b)) + " " + text(show(c)) + " " + text(show(d) - 5) + " | " + text(show(e) + 2) + " " + text(show(f)) + " " + text(show(g) - 4) + " | " + text(5
|> nested
|> showNested) + " " + text(3
|> nested
|> showNested) + " | " + text(Ashes.Collection.List.length(noise)) + " " + text(loop(0)(0)) + "," + text(loop(1)(0)) + "," + text(loop(2)(0)) + "," + text(loop(10000)(0)) + " " + text(showAll(many)(0)))
