// expect: 100 1000 n1 | 145 1000 n1 | 7600 1000 n1 | 1509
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

let bump (xs: List(Int)) (state: State) =
    match sum(xs)(0) with
        | n ->
            match fresh(state.supply) with
                | (v, next) -> state with supply = (next with nextId = v + n)

let recursive bumped (n: Int) (state: State) =
    if n == 0
    then state
    else
        state
        |> bump(range2(5)([]))
        |> bumped(n - 1)

let skipping (flag: Bool) (state: State) =
    if flag
    then state
    else
        match fresh(state.supply) with
            | (v, next) ->
                if v == 101
                then state
                else state with supply = next

let recursive history (n: Int) (earlier: List(State)) (state: State) =
    if n == 0
    then state :: earlier
    else
        state
        |> skipping(n == 2)
        |> history(n - 1)(state :: earlier)

let recursive ids (xs: List(State)) (acc: Int) =
    match xs with
        | [] -> acc
        | state :: rest ->
            match state.supply with
                | supply -> ids(rest)(acc + supply.nextId + count(supply.notes)(0))

let kept (n: Int) =
    match history(n)([])(start) with
        | states ->
            match count(churn(1000)([]))(0) with
                | made -> Ashes.Text.fromInt(ids(states)(0) + made)

Ashes.IO.print(summary(bumped(0)(start)) + " | " + summary(bumped(3)(start)) + " | " + summary(bumped(500)(start)) + " | " + kept(4))
