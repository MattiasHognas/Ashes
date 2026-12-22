// expect: 100 1000 n1 0 | 101 1000 n1 1 | 1100 1000 n1 500500 | 103 1000 n1 5 | 1100 1000 n1 500499 | 410 1006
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

let recursive counting (variables: List(Int)) (seen: Int) (state: State) =
    match variables with
        | [] -> (state, seen)
        | variable :: rest ->
            match fresh(state.supply) with
                | (_, nextSupply) -> counting(rest)(seen + variable)((state with supply = nextSupply))

let recursive spines (variables: List(Int)) (groups: List(List(Int))) (state: State) =
    match variables with
        | [] -> (state, groups)
        | variable :: rest ->
            match fresh(state.supply) with
                | (_, nextSupply) -> spines(rest)(rest :: groups)((state with supply = nextSupply))

let recursive history (variables: List(Int)) (seen: Int) (earlier: List(State)) (state: State) =
    match variables with
        | [] -> (state :: earlier, seen)
        | variable :: rest ->
            match fresh(state.supply) with
                | (_, nextSupply) -> history(rest)(seen + variable)(state :: earlier)((state with supply = nextSupply))

let recursive heads (xs: List(List(Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | (x :: _) :: rest -> heads(rest)(acc + x)
        | [] :: rest -> heads(rest)(acc)

let recursive ids (xs: List(State)) (acc: Int) =
    match xs with
        | [] -> acc
        | state :: rest ->
            match state.supply with
                | supply -> ids(rest)(acc + supply.nextId + count(supply.notes)(0))

let describe (state: State) =
    match (count(churn(1000)([]))(0), state.supply) with
        | (n, supply) -> Ashes.Text.fromInt(supply.nextId) + " " + Ashes.Text.fromInt(n) + " " + firstOr(supply.notes)

let counted (n: Int) =
    match counting(range(n)([]))(0)(start) with
        | (state, seen) -> describe(state) + " " + Ashes.Text.fromInt(seen)

let spined (n: Int) =
    match spines(range(n)([]))([])(start) with
        | (state, groups) ->
            describe(state) + " " + Ashes.Text.fromInt(heads(groups)(0))

let kept (n: Int) =
    match history(range(n)([]))(0)([])(start) with
        | (states, seen) ->
            match count(churn(1000)([]))(0) with
                | made ->
                    Ashes.Text.fromInt(ids(states)(0)) + " " + Ashes.Text.fromInt(made + seen)

Ashes.IO.print(counted(0) + " | " + counted(1) + " | " + counted(1000) + " | " + spined(3) + " | " + spined(1000) + " | " + kept(3))
