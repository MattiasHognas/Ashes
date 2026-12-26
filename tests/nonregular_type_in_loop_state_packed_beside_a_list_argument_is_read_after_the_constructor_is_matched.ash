// expect: 100 1000 n1 0 | 101 1000 n1 2 | 600 1000 n1 1000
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

type Pack =
    | Pack(List(Int), State)

let pack (xs: List(Int)) (state: State) =
    match fresh(state.supply) with
        | (_, next) -> Pack(xs)((state with supply = next))

let unpack (packed: Pack) (extra: List(Int)) =
    match packed with
        | Pack(x :: _, state) -> (x, extra, state)
        | Pack([], state) -> (0, extra, state)

let recursive packs (n: Int) (state: State) (acc: Int) =
    if n == 0
    then (state, acc)
    else
        match []
        |> range2(2)
        |> unpack(pack(range2(3)([]))(state)) with
            | (x, e :: _, next) -> packs(n - 1)(next)(acc + x + e)
            | (x, [], next) -> packs(n - 1)(next)(acc + x)

let packed (n: Int) =
    match packs(n)(start)(0) with
        | (state, acc) -> summary(state) + " " + Ashes.Text.fromInt(acc)

Ashes.IO.print(packed(0) + " | " + packed(1) + " | " + packed(500))
