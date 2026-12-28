// expect: used! 101 n1 1000 none 107 1 | 102 n1 1101 none 105 1 | 103 n1 1206 s1 113 1 | 601 n1 177000 s1 611 1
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

let recursive freshen (variables: List(Int)) (renaming: List((Int, Int))) (state: State) =
    match variables with
        | [] -> (state, renaming)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) -> freshen(rest)((variable, v) :: renaming)((state with supply = nextSupply))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

type Entry =
    | id: Int
    | label: Str
    | from: Supply

let entry (v: Int) (supply: Supply) = Entry(id = v, label = "e" + Ashes.Text.fromInt(v), from = supply)

let label (v: Int) = "k" + Ashes.Text.fromInt(v)

let labelsOf (v: Int) (supply: Supply) = [label(v), label(v + 1), firstOr(supply.notes) + "x"]

let recursive range2 (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else range2(n - 1)(n :: acc)

let recursive sum (xs: List(Int)) (n: Int) =
    match xs with
        | [] -> n
        | x :: rest -> sum(rest)(n + x)

let total2 (f: Int -> Int -> Int) (xs: List(Int)) (n: Int) =
    match xs with
        | [] -> n
        | x :: _ -> f(n)(x)

let recursive entries (n: Int) (acc: List(Entry)) =
    if n == 0
    then acc
    else entries(n - 1)(entry(n)(start.supply) :: acc)

let recursive strs (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else strs(n - 1)("s" + Ashes.Text.fromInt(n) :: acc)

let pickAny f names made (state: State) =
    match fresh(state.supply) with
        | (v, next) ->
            if f(v)
            then ((state with supply = next), names, entry(v)(next) :: made)
            else ((state with supply = next), [], [entry(v)(next)])

let recursive drive (f: Int -> Bool) (n: Int) (state: State) (names: List(Str)) (made: List(Entry)) (acc: Int) =
    if n == 0
    then (state, names, made, acc)
    else
        match pickAny(f)(strs(3)([]))(entries(2)([]))(state) with
            | (st, more, some) ->
                match some with
                    | [] -> drive(f)(n - 1)(st)(names)(made)(acc + count(more)(0))
                    | e :: _ -> drive(f)(n - 1)(st)(more)(some)(acc + e.id + count(more)(0))

let recursive ids (xs: List(Entry)) (acc: Int) =
    match xs with
        | [] -> acc
        | e :: rest -> ids(rest)(acc + e.id + Ashes.Text.length(e.label))

let shown (n: Int) =
    match pickAny(given (_) -> true)([1, 2])(entries(1)([]))(start) with
        | (st0, nums, first) ->
            match drive(given (v) -> v / 2 * 2 == v)(n)(st0)([])(first)(0) with
                | (st, names, made, acc) ->
                    match (count(churn(1000)([]))(0), st.supply) with
                        | (made2, sup) ->
                            Ashes.Text.fromInt(sup.nextId) + " " + firstOr(sup.notes) + " " + Ashes.Text.fromInt(acc + made2) + " " + firstOr(names) + " " + Ashes.Text.fromInt(ids(made)(0)) + " " + Ashes.Text.fromInt(match nums with
                                | x :: _ -> x
                                | [] -> 0)

Ashes.IO.print(usedThunk(Unit) + " " + shown(0) + " | " + shown(1) + " | " + shown(2) + " | " + shown(500))
