// expect: used! 100 1000 n1 0 0 | 101 1000 n1 5 1 | 102 1000 n1 5 2 | 800 1000 n1 5 115649 | 400 1000 n1 5 300 | 400 1000 n1 0 74850 | 101 1000 n1 10 | 101 1000 n1 100
// The declining helper is used: called once, its result printed before the rest.
type Nest(a) =
    | L(a)
    | N(Nest(List(a)))

type Supply =
    | nextId: Int
    | notes: List(Str)

type State =
    | supply: Supply
    | k: Maybe(Nest(Int))
    | l: Str

let fresh : Supply -> (Int, Supply) =
    given (supply) -> (supply.nextId, (supply with nextId = supply.nextId + 1))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let recursive range (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let firstOr (xs: List(Str)) =
    match xs with
        | x :: _ -> x
        | [] -> "none"

let start = State(supply = Supply(nextId = 100, notes = ["n" + "1"]), k = Some(N(L([7]))), l = "l" + "x")

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive range2 (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else range2(n - 1)(n :: acc)

let recursive sum (xs: List(Int)) (n: Int) =
    match xs with
        | [] -> n
        | x :: rest -> sum(rest)(n + x)

let summary (state: State) =
    match (count(churn(1000)([]))(0), state.supply) with
        | (n, supply) -> Ashes.Text.fromInt(supply.nextId) + " " + Ashes.Text.fromInt(n) + " " + firstOr(supply.notes)

let choose (f: List(Int) -> Bool) (xs: List(Int)) (state: State) =
    match fresh(state.supply) with
        | (v, next) ->
            if f(xs)
            then ((state with supply = next), xs)
            else ((state with supply = next), [v])

let even (xs: List(Int)) = sum(xs)(0) / 2 * 2 == sum(xs)(0)

let recursive drive (f: List(Int) -> Bool) (n: Int) (state: State) (kept: List(Int)) (acc: Int) =
    if n == 0
    then (state, kept, acc)
    else
        match choose(f)(range2(n / 100 + 3)([]))(state) with
            | (next, x :: rest) -> drive(f)(n - 1)(next)(rest)(acc + x)
            | (next, []) -> drive(f)(n - 1)(next)(kept)(acc)

let driven (f: List(Int) -> Bool) (n: Int) =
    match drive(f)(n)(start)([])(0) with
        | (state, kept, acc) ->
            summary(state) + " " + Ashes.Text.fromInt(sum(kept)(0)) + " " + Ashes.Text.fromInt(acc)

let once (f: List(Int) -> Bool) =
    match choose(f)(range2(4)([]))(start) with
        | (state, kept) ->
            summary(state) + " " + Ashes.Text.fromInt(sum(kept)(0))

Ashes.IO.print(usedThunk(Unit) + " " + driven(even)(0) + " | " + driven(even)(1) + " | " + driven(even)(2) + " | " + driven(even)(700) + " | " + driven(given (_) -> true)(300) + " | " + driven(given (_) -> false)(300) + " | " + once(even) + " | " + once(given (_) -> false))
