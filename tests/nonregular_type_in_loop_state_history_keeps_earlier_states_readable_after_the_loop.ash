// expect: 103 1000 306 lx n1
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

let recursive walk (variables: List(Int)) (history: List(State)) (state: State) =
    match variables with
        | [] -> (state, history)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) -> walk(rest)(state :: history)((state with supply = nextSupply, l = state.l + Ashes.Text.fromInt(v - variable)))

let idOf (s: State) =
    match s.supply with
        | sup -> sup.nextId + count(sup.notes)(0)

let recursive sumIds (states: List(State)) (acc: Int) =
    match states with
        | [] -> acc
        | s :: rest -> sumIds(rest)(acc + idOf(s))

let recursive lastL (states: List(State)) (fallback: Str) =
    match states with
        | [] -> fallback
        | s :: rest -> lastL(rest)(s.l)

match walk(range(3)([]))([])(start) with
    | (st, history) ->
        match (count(churn(1000)([]))(0), st.supply) with
            | (n, sup) ->
                Ashes.IO.print(Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumIds(history)(0)) + " " + lastL(history)("none") + " " + firstOr(sup.notes))
