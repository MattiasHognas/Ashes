// expect: 200 lx 1150 n1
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

let recursive outer (n: Int) (state: State) (total: Int) =
    if n == 0
    then (state, total)
    else
        match freshen([1, 2])([])(state) with
            | (next, renaming) ->
                outer(n - 1)(next)(total + count(churn(3)([]))(0))

match outer(50)(start)(0) with
    | (st, total) ->
        match (count(churn(1000)([]))(0), st.supply) with
            | (n, sup) -> Ashes.IO.print(Ashes.Text.fromInt(sup.nextId) + " " + st.l + " " + Ashes.Text.fromInt(n + total) + " " + firstOr(sup.notes))
