// expect: used! 107 1000 107001104 62704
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

let later (xs: List(Int)) =
    match freshen(xs)([])(start) with
        | (st, _) ->
            given (u) ->
                match st.supply with
                    | sup -> sup.nextId + u + count(sup.notes)(0)

let laterOr (xs: List(Int)) =
    match xs with
        | [] ->
            given (u) -> u
        | _ :: rest -> later(rest)

let recursive drive (n: Int) (f: Int -> Int) (acc: Int) =
    if n == 0
    then acc + f(1)
    else
        drive(n - 1)([]
        |> range(n / 100)
        |> later)(acc + f(1) + later([1, 2])(3))

let held =
    [[]
    |> range(5)
    |> later, laterOr([]), []
    |> range(3)
    |> laterOr]

let recursive all (fs: List(Int -> Int)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> all(rest)(acc * 1000 + f(1))

let f =
    []
    |> range(5)
    |> later

let made =
    count(churn(1000)([]))(0)

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(f(1)) + " " + Ashes.Text.fromInt(made) + " " + Ashes.Text.fromInt(all(held)(0)) + " " + Ashes.Text.fromInt(drive(300)(given (u) -> u)(0)))
