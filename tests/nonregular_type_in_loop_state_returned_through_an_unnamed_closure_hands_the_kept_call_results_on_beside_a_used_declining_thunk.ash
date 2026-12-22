// expect: used! 100 lx 1000 n1 | 104 lx 1000 n1 107 | 100 lx 1000 n1 0 | 101 lx 1000 n1 0 | 600 lx 1000 n1 3270 | 106 lx 1000 n1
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

let apply (f: List(Int) -> (State, List((Int, Int)))) (xs: List(Int)) = f(xs)

let pick (flag: Bool) (first: State -> State) (second: State -> State) (state: State) =
    if flag
    then first(state)
    else second(state)

let step (state: State) =
    match fresh(state.supply) with
        | (_, next) -> state with supply = next

let keep (state: State) = state

let recursive drive (first: State -> State) (second: State -> State) (n: Int) (state: State) (earlier: List(State)) =
    if n == 0
    then (state, earlier)
    else
        match pick(n / 2 * 2 == n)(first)(second)(state) with
            | next ->
                drive(first)(second)(n - 1)(next)(if n / 100 * 100 == n
                then next :: earlier
                else earlier)

let recursive nested (n: Int) (state: State) =
    if n == 0
    then state
    else
        match state
        |> step
        |> nested(n - 1) with
            | inner -> step(inner)

let recursive ids (xs: List(State)) (acc: Int) =
    match xs with
        | [] -> acc
        | state :: rest ->
            match state.supply with
                | supply -> ids(rest)(acc + supply.nextId + count(supply.notes)(0))

let summary (state: State) =
    match (count(churn(1000)([]))(0), state.supply) with
        | (n, supply) -> Ashes.Text.fromInt(supply.nextId) + " " + state.l + " " + Ashes.Text.fromInt(n) + " " + firstOr(supply.notes)

let applied (n: Int) =
    match []
    |> range(n)
    |> apply(given (xs) -> freshen(xs)([])(start)) with
        | (state, renaming) ->
            match renaming with
                | (a, b) :: _ -> summary(state) + " " + Ashes.Text.fromInt(a + b)
                | [] -> summary(state)

let driven (n: Int) =
    match drive(step)(keep)(n)(start)([]) with
        | (state, earlier) ->
            summary(state) + " " + Ashes.Text.fromInt(ids(earlier)(0))

Ashes.IO.print(usedThunk(Unit) + " " + applied(0) + " | " + applied(4) + " | " + driven(1) + " | " + driven(2) + " | " + driven(1000) + " | " + summary(nested(3)(start)))
