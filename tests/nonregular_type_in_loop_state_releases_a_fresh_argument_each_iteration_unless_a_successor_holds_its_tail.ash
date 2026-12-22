// expect: 100 1000 n1 0 | 401 1000 n1 37802 | 400 1000 n1 39600 | 107 1000 n1 9 0 | 108 1000 n1 107 7 | 107 1000 n1 9 | 108 1000 n1 107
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

let bump (xs: List(Int)) (state: State) =
    match fresh(state.supply) with
        | (v, next) ->
            match xs with
                | x :: rest ->
                    if x == -1
                    then (state, rest)
                    else
                        ((state with supply = next), if v / 2 * 2 == v
                        then rest
                        else [v])
                | [] -> (state, [])

let recursive dropping (n: Int) (state: State) (acc: Int) =
    if n == 0
    then (state, acc)
    else
        match bump(range2(50)([]))(state) with
            | (st, x :: _) -> dropping(n - 1)(st)(acc + x)
            | (st, []) -> dropping(n - 1)(st)(acc)

let recursive keeping (n: Int) (state: State) (kept: List(List(Int))) =
    if n == 0
    then (state, kept)
    else
        match bump(range2(5)([]))(state) with
            | (st, ys) ->
                let held = ys
                in keeping(n - 1)(st)(held :: kept)

let recursive last (n: Int) (state: State) (ys: List(Int)) =
    match bump(range2(4)([]))(state) with
        | (st, zs) ->
            if n == 0
            then (st, zs, ys)
            else
                last(n - 1)(st)(match zs with
                    | _ :: more -> more
                    | [] -> ys)

let recursive ending (n: Int) (state: State) (acc: Int) =
    match bump(range2(4)([]))(state) with
        | (st, zs) ->
            if n == 0
            then (st, zs)
            else ending(n - 1)(st)(acc + sum(zs)(0))

let recursive sums (xs: List(List(Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sums(rest)(acc + sum(x)(0))

let id (state: State) =
    match (count(churn(1000)([]))(0), state.supply) with
        | (n, supply) -> Ashes.Text.fromInt(supply.nextId) + " " + Ashes.Text.fromInt(n) + " " + firstOr(supply.notes)

let one (n: Int) =
    match dropping(n)(start)(0) with
        | (st, acc) -> id(st) + " " + Ashes.Text.fromInt(acc)

let two (n: Int) =
    match keeping(n)(start)([]) with
        | (st, kept) ->
            id(st) + " " + Ashes.Text.fromInt(sums(kept)(0))

let three (n: Int) =
    match last(n)(start)([9]) with
        | (st, zs, ys) ->
            id(st) + " " + Ashes.Text.fromInt(sum(zs)(0)) + " " + Ashes.Text.fromInt(sum(ys)(0))

let four (n: Int) =
    match ending(n)(start)(0) with
        | (st, zs) ->
            id(st) + " " + Ashes.Text.fromInt(sum(zs)(0))

Ashes.IO.print(one(0) + " | " + one(301) + " | " + two(300) + " | " + three(6) + " | " + three(7) + " | " + four(6) + " | " + four(7))
